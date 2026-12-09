using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.Extensions.Options;

namespace EarlyInterventionCare.Api.Services.Email;

// Explicit opt-in for real mail; never relax the fixture or auto-register an account.
public static class ParentOtpDeliveryPolicy
{
    internal const string Hybrid = "SyntheticAcceptanceHybrid";
    internal const string Synthetic07 = "parent-07@example.invalid";
    internal const string Synthetic11 = "parent-11@example.invalid";
    internal const string Smtp11 = "fjumiiafhir@gmail.com";

    internal static bool IsAllowed(ParentMvpOptions options, string normalizedEmail)
    {
        if (options.DeliveryMode == Hybrid)
            return options.Enabled &&
                ((normalizedEmail == Synthetic07 && options.SyntheticEmails.Contains(Synthetic07, StringComparer.Ordinal)) ||
                 (normalizedEmail == Smtp11 && options.ApprovedEmail == Smtp11));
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
        var normalized = EmailAddressIdentity.LookupKey(email);
        if ((o.DeliveryMode != "Smtp" && !(o.DeliveryMode == ParentOtpDeliveryPolicy.Hybrid &&
             normalized == ParentOtpDeliveryPolicy.Smtp11)) || !ParentOtpDeliveryPolicy.IsAllowed(o, normalized))
            throw ParentOtpDeliveryPolicy.Unavailable();
        return sender.SendCodeAsync(email, code, 5, ct);
    }
}

internal sealed class HybridParentOtpDelivery(SyntheticParentOtpDelivery synthetic, SmtpParentOtpDelivery smtp) : IParentOtpDelivery
{
    public Task DeliverAsync(string email, string code, CancellationToken ct) =>
        throw ParentOtpDeliveryPolicy.Unavailable();

    public Task DeliverChallengeAsync(string email, string code, string challengeId, DateTimeOffset expiresAt,
        CancellationToken ct) => EmailAddressIdentity.LookupKey(email) switch
        {
            ParentOtpDeliveryPolicy.Synthetic07 => synthetic.DeliverChallengeAsync(email, code, challengeId, expiresAt, ct),
            ParentOtpDeliveryPolicy.Smtp11 => smtp.DeliverAsync(email, code, ct),
            _ => throw ParentOtpDeliveryPolicy.Unavailable()
        };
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
        services.AddSingleton<HybridParentOtpDelivery>();
        services.AddSingleton<IParentOtpDelivery>(sp =>
            sp.GetRequiredService<IOptions<ParentMvpOptions>>().Value.DeliveryMode switch
            {
                "Synthetic" => sp.GetRequiredService<SyntheticParentOtpDelivery>(),
                "Smtp" => sp.GetRequiredService<SmtpParentOtpDelivery>(),
                ParentOtpDeliveryPolicy.Hybrid when mailbox is not null => sp.GetRequiredService<HybridParentOtpDelivery>(),
                _ => throw ParentOtpDeliveryPolicy.Unavailable()
            });
        return services;
    }
}
