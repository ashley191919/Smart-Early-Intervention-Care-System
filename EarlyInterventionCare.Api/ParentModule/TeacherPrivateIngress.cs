using EarlyInterventionCare.Api.Services.Email;

namespace EarlyInterventionCare.Api.ParentModule;

public sealed class TeacherPrivateIngress
{
    private readonly Uri? origin;
    private TeacherPrivateIngress(Uri? origin) => this.origin = origin;

    internal static TeacherPrivateIngress Load(IConfiguration configuration, IHostEnvironment environment)
    {
        var value = configuration["ParentModule:TeacherPrivateOrigin"];
        if (string.IsNullOrWhiteSpace(value))
            return new(null);

        if (!environment.IsEnvironment("SyntheticAcceptance") ||
            configuration["ParentMvp:DeliveryMode"] != ParentOtpDeliveryPolicy.Hybrid ||
            !Uri.TryCreate(value, UriKind.Absolute, out var origin) || origin.Scheme != Uri.UriSchemeHttps ||
            origin.HostNameType != UriHostNameType.Dns || !origin.Host.EndsWith(".ts.net", StringComparison.Ordinal) ||
            origin.UserInfo.Length != 0 || value != origin.GetLeftPart(UriPartial.Authority))
            throw new InvalidOperationException("TEACHER_PRIVATE_ORIGIN_REJECTED");

        var allowedHosts = (configuration["AllowedHosts"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (allowedHosts.Length != 2 ||
            !allowedHosts.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(["localhost", origin.Host]))
            throw new InvalidOperationException("TEACHER_PRIVATE_HOSTS_REJECTED");

        return new(origin);
    }

    public string InvitationOrigin(HttpRequest request) =>
        origin?.GetLeftPart(UriPartial.Authority) ?? $"{request.Scheme}://{request.Host}";

    internal bool Allows(HttpRequest request)
    {
        if (origin is null)
            return true;
        if (string.Equals(request.Host.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            return request.Host.Port == 5191;
        if (!string.Equals(request.Host.Host, origin.Host, StringComparison.OrdinalIgnoreCase) ||
            !request.IsHttps || (request.Host.Port ?? 443) != origin.Port)
            return false;

        if (request.Path.StartsWithSegments("/api/teacher-workspace"))
            return HttpMethods.IsGet(request.Method) || HttpMethods.IsPost(request.Method) || HttpMethods.IsPut(request.Method);
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            return false;

        var path = request.Path.Value;
        if (path is "/" or "/index.html")
            return request.Query.Count == 1 && HasQuery(request, "role", "teacher");
        if (path == "/teacher-workspace.html")
            return HasQuery(request, "mode", "parent-authorized");
        if (path == "/structured-questionnaire.html")
            return HasQuery(request, "mode", "parent-authorized") && HasQuery(request, "role", "teacher") &&
                !request.Query.ContainsKey("template");
        return IsSharedAsset(request.Path);
    }

    private static bool HasQuery(HttpRequest request, string key, string value) =>
        request.Query.TryGetValue(key, out var values) && values.Count == 1 && values[0] == value;

    private static bool IsSharedAsset(PathString path)
    {
        var extension = Path.GetExtension(path.Value);
        if (path.Value is null || path.Value.Contains("..", StringComparison.Ordinal) || path.Value.Contains('\\'))
            return false;
        return (path.StartsWithSegments("/js") || path.StartsWithSegments("/parent-mvp/js")) && extension == ".js" ||
            (path.StartsWithSegments("/css") || path.StartsWithSegments("/parent-mvp/css")) && extension == ".css" ||
            path.StartsWithSegments("/images") && extension is ".png" or ".svg" or ".jpg" or ".webp";
    }
}
