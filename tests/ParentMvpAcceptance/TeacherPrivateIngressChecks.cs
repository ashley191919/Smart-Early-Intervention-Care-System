using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.ParentModule;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

internal static class TeacherPrivateIngressChecks
{
    private const string PrivateHost = "acceptance.example.ts.net";
    private const string PrivateOrigin = "https://" + PrivateHost + ":8443";
    private static readonly string[] Allowed = [
        "/?role=teacher", "/teacher-workspace.html?mode=parent-authorized",
        "/structured-questionnaire.html?mode=parent-authorized&role=teacher&taskId=example",
        "/js/teacher-access.js", "/parent-mvp/css/role-mobile-header.css", "/images/hospital-logo.png",
        "/api/teacher-workspace/task"
    ];

    internal static void Run()
    {
        var env = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "SyntheticAcceptance" }).Environment;
        var data = new Dictionary<string, string?>
        {
            ["ParentModule:TeacherPrivateOrigin"] = PrivateOrigin,
            ["ParentMvp:DeliveryMode"] = "SyntheticAcceptanceHybrid",
            ["AllowedHosts"] = "localhost;" + PrivateHost
        };
        IConfiguration Configuration() => new ConfigurationBuilder().AddInMemoryCollection(data).Build();
        var ingress = TeacherPrivateIngress.Load(Configuration(), env);
        var local = Request("localhost:5191", "/api/parent/sample");
        Check(ingress.Allows(local), "existing loopback route preserved");
        local.Headers["X-Forwarded-Host"] = "untrusted.example";
        var invite = TeacherInvitation.Generate(ingress.InvitationOrigin(local), "synthetic-code");
        Check(invite.Url == PrivateOrigin + "/?role=teacher#code=synthetic-code" &&
            invite.QrImage.StartsWith("data:image/png;base64,", StringComparison.Ordinal), "invitation and QR use fixed private origin");
        foreach (var path in Allowed)
            Check(ingress.Allows(Request(PrivateHost + ":8443", path)), "teacher route allowed");
        Check(ingress.Allows(Request(PrivateHost + ":8443", "/api/teacher-workspace/verify", method: "POST")),
            "teacher verification route preserved");
        foreach (var path in new[]
                 {
                     "/api/auth/staff-session", "/api/parent/cases", "/api/dev/teacher-workspace/task",
                     "/?role=parent", "/?role=teacher&view=preview", "/teacher-workspace.html?mode=demo",
                     "/structured-questionnaire.html?role=teacher&mode=parent-authorized&template=demo",
                     "/forms/catalog.json", "/staff-login.html"
                 })
            Check(!ingress.Allows(Request(PrivateHost + ":8443", path)), "private host rejects unrelated surface");
        var http = Request(PrivateHost + ":8443", "/api/teacher-workspace/task", scheme: "http");
        http.Headers["X-Forwarded-Proto"] = "https";
        Check(!ingress.Allows(http) && !ingress.Allows(Request(PrivateHost, "/api/teacher-workspace/task")) &&
            !ingress.Allows(Request("untrusted.example:8443", "/api/teacher-workspace/task")),
            "verified upstream TLS and exact port required");
        data["AllowedHosts"] = "*";
        Check(Reject(() => TeacherPrivateIngress.Load(Configuration(), env)), "wildcard hosts rejected");
        data["AllowedHosts"] = "localhost;" + PrivateHost;
        data["ParentModule:TeacherPrivateOrigin"] = "https://untrusted.example";
        Check(Reject(() => TeacherPrivateIngress.Load(Configuration(), env)), "non-tailnet URL rejected");
        data["ParentModule:TeacherPrivateOrigin"] = PrivateOrigin;
        env.EnvironmentName = "Production";
        Check(Reject(() => TeacherPrivateIngress.Load(Configuration(), env)), "outside acceptance rejected");
        data.Remove("ParentModule:TeacherPrivateOrigin");
        Check(TeacherPrivateIngress.Load(Configuration(), env).InvitationOrigin(local) == "https://localhost:5191",
            "unset private origin preserves existing invitation links");
        Console.WriteLine("Teacher private ingress targeted checks passed.");
    }

    private static HttpRequest Request(string host, string target, string scheme = "https", string method = "GET")
    {
        var request = new DefaultHttpContext().Request;
        var parts = target.Split('?', 2);
        request.Host = new HostString(host);
        request.Scheme = scheme;
        request.Method = method;
        request.Path = parts[0];
        if (parts.Length == 2) request.QueryString = new QueryString("?" + parts[1]);
        return request;
    }

    private static bool Reject(Action action)
    {
        try { action(); return false; }
        catch (InvalidOperationException) { return true; }
    }
    private static void Check(bool result, string label)
    {
        if (!result) throw new InvalidOperationException(label);
    }
}
