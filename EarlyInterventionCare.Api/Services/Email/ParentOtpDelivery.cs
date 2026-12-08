using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.Extensions.Options;

namespace EarlyInterventionCare.Api.Services.Email;

// Explicit opt-in for real mail; never relax the fixture or auto-register an account.
public static class ParentOtpDeliveryPolicy
{
    internal static bool IsAllowed(ParentMvpOptions options, string normalizedEmail)
    {
        if (options.DeliveryMode == "Synthetic" && options.SyntheticEmails.Length > 0)
            return options.Enabled && options.SyntheticEmails.Contains(normalizedEmail, StringComparer.Ordinal);

        return string.Equals(AllowedEmail(options), normalizedEmail, StringComparison.Ordinal);
    }

    public static string AllowedEmail(ParentMvpOptions options)
    {
        if (!options.Enabled) throw Unavailable();
        var value = options.DeliveryMode switch
        {
            "Synthetic" => options.SyntheticEmail,
            "Smtp" => options.ApprovedEmail,
            _ => throw Unavailable()
        };
        string email;
        try { email = EmailAddressIdentity.LookupKey(value); }
        catch (CaseAccessException) { throw Unavailable(); }
        var synthetic = email.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);
        if ((options.DeliveryMode == "Synthetic") != synthetic) throw Unavailable();
        return email;
    }

    public static CaseAccessException Unavailable() =>
        new("EMAIL_LOGIN_UNAVAILABLE", 503, "登入服務暫時無法使用，請稍後重試。");
}

public sealed class SmtpParentOtpDelivery(IOptions<ParentMvpOptions> options, IParentEmailSender sender)
    : IParentOtpDelivery
{
    public Task DeliverAsync(string email, string code, CancellationToken ct)
    {
        var o = options.Value;
        if (o.DeliveryMode != "Smtp" ||
            !string.Equals(EmailAddressIdentity.LookupKey(email), ParentOtpDeliveryPolicy.AllowedEmail(o), StringComparison.Ordinal))
            throw ParentOtpDeliveryPolicy.Unavailable();
        return sender.SendCodeAsync(email, code, 5, ct);
    }
}

public static class ParentOtpDeliveryRegistration
{
    public static IServiceCollection AddParentOtpDelivery(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment environment)
    {
        var mailbox = SyntheticOtpMailbox.Configure(configuration, environment);
        services.Configure<ParentEmailOptions>(configuration.GetSection("Email"));
        services.AddSingleton<IParentEmailTransport, MailKitParentEmailTransport>();
        services.AddSingleton<IParentEmailSender, ParentEmailSender>();
        services.AddSingleton(new SyntheticParentOtpDelivery(mailbox));
        services.AddSingleton<SmtpParentOtpDelivery>();
        services.AddSingleton<IParentOtpDelivery>(sp =>
            sp.GetRequiredService<IOptions<ParentMvpOptions>>().Value.DeliveryMode switch
            {
                "Synthetic" => sp.GetRequiredService<SyntheticParentOtpDelivery>(),
                "Smtp" => sp.GetRequiredService<SmtpParentOtpDelivery>(),
                _ => throw ParentOtpDeliveryPolicy.Unavailable()
            });
        return services;
    }
}
