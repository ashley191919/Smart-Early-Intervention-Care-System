using EarlyInterventionCare.Api.Services.Email;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

var pass = 0;
void Check(bool value, string label) { if (!value) throw new Exception(label); pass++; }
async Task Reject(Func<Task> action, string code)
{
    try { await action(); throw new Exception("Expected rejection"); }
    catch (CaseAccessException e) { Check(e.Code == code && e.InnerException == null, "safe rejection"); }
}
var options = new ParentMvpOptions { Enabled = true, DeliveryMode = "Smtp", ApprovedEmail = "recipient@example.com" };
var transport = new RecordingTransport();
var mail = new ParentEmailOptions { SmtpHost = "smtp.example.com", SmtpPort = 587,
    Username = "test-user", Password = "test-only-never-a-real-password", FromAddress = "sender@example.com" };
var sender = new ParentEmailSender(Options.Create(mail), transport);
var delivery = new SmtpParentOtpDelivery(Options.Create(options), sender);
await delivery.DeliverAsync("recipient@example.com", "123456", default);
Check(transport.Calls == 1, "one delivery attempt");
Check(transport.To == "recipient@example.com" && transport.From == mail.FromAddress, "exact recipient and sender");
Check(transport.Body.Contains("123456") && transport.Body.Contains("5 分鐘"), "code and expiry");
Check(transport.Subject.Contains("登入驗證碼"), "login purpose");
await Reject(() => delivery.DeliverAsync("other@example.com", "123456", default), "EMAIL_LOGIN_UNAVAILABLE");
Check(transport.Calls == 1, "unapproved recipient never reaches SMTP");
mail.SmtpPort = 25;
await Reject(() => delivery.DeliverAsync("recipient@example.com", "123456", default), "EMAIL_SERVICE_UNAVAILABLE");
Check(transport.Calls == 1, "no plaintext SMTP"); mail.SmtpPort = 587;
transport.Fail = true;
await Reject(() => delivery.DeliverAsync("recipient@example.com", "123456", default), "EMAIL_SERVICE_UNAVAILABLE");
Check(transport.Calls == 2, "failure is not retried"); transport.Fail = false;
await Reject(() => delivery.DeliverAsync("recipient@example.com", "bad-code", default), "INVALID_INPUT");
Check(transport.Calls == 2, "bad code never reaches SMTP");
options.Enabled = false;
await Reject(() => delivery.DeliverAsync("recipient@example.com", "123456", default), "EMAIL_LOGIN_UNAVAILABLE");
options.Enabled = true; options.ApprovedEmail = "recipient@example.invalid";
await Reject(() => delivery.DeliverAsync("recipient@example.invalid", "123456", default), "EMAIL_LOGIN_UNAVAILABLE");
options.DeliveryMode = "Unknown";
await Reject(() => delivery.DeliverAsync("recipient@example.com", "123456", default), "EMAIL_LOGIN_UNAVAILABLE");
options.DeliveryMode = "Synthetic"; options.SyntheticEmail = "recipient@example.com";
await Reject(() => Task.FromResult(ParentOtpDeliveryPolicy.AllowedEmail(options)), "EMAIL_LOGIN_UNAVAILABLE");
options.SyntheticEmail = "parent@example.invalid";
Check(ParentOtpDeliveryPolicy.AllowedEmail(options) == "parent@example.invalid", "synthetic mode remains isolated");
foreach (var mode in new[] { "Synthetic", "Smtp" })
{
    var services = new ServiceCollection();
    services.Configure<ParentMvpOptions>(o => o.DeliveryMode = mode);
    services.AddParentOtpDelivery(new ConfigurationBuilder().Build());
    using var provider = services.BuildServiceProvider();
    var actual = provider.GetRequiredService<IParentOtpDelivery>();
    Check(mode == "Smtp" ? actual is SmtpParentOtpDelivery : actual is SyntheticParentOtpDelivery, "configured DI mode");
}
Console.WriteLine($"RESULT: {pass} PASS, 0 FAIL; recording transport only, no external mail.");

sealed class RecordingTransport : IParentEmailTransport
{
    public int Calls; public bool Fail; public string To = "", From = "", Body = "", Subject = "";
    public Task SendAsync(ParentEmailOptions options, MimeMessage message, CancellationToken ct)
    {
        Calls++; To = message.To.Mailboxes.Single().Address; From = message.From.Mailboxes.Single().Address;
        Body = message.TextBody ?? ""; Subject = message.Subject ?? "";
        if (Fail) throw new Exception("private SMTP response that must not escape");
        return Task.CompletedTask;
    }
}
