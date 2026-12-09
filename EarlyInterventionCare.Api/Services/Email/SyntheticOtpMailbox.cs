using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using EarlyInterventionCare.Api.Services.Cases;
using MySqlConnector;

namespace EarlyInterventionCare.Api.Services.Email;

internal sealed class SyntheticOtpMailbox(string directory, IReadOnlySet<string> emails)
{
    internal static SyntheticOtpMailbox? Configure(IConfiguration configuration, IHostEnvironment environment)
    {
        var options = configuration.GetSection("ParentMvp").Get<ParentMvpOptions>() ?? new();
        var hybrid = options.DeliveryMode == ParentOtpDeliveryPolicy.Hybrid;
        if (!hybrid && options.SyntheticEmails.Length == 0 && options.SyntheticMailboxDirectory.Length == 0)
            return null;

        if (!OperatingSystem.IsWindows() || !environment.IsEnvironment("SyntheticAcceptance") ||
            !options.Enabled || (hybrid ? options.ApprovedEmail != ParentOtpDeliveryPolicy.Smtp11 :
                options.DeliveryMode != "Synthetic" || options.ApprovedEmail.Length != 0))
            throw new InvalidOperationException("SYNTHETIC_OTP_ENVIRONMENT_REJECTED");
        if (hybrid && (configuration["urls"] != "https://127.0.0.1:5191" ||
            configuration.GetSection("Kestrel:Endpoints").GetChildren().Any() ||
            !(configuration.GetSection("StaffSession:TrustedOrigins").Get<string[]>() ?? [])
                .SequenceEqual(["https://localhost:5191"])))
            throw new InvalidOperationException("SYNTHETIC_OTP_LISTENER_REJECTED");

        var connection = new MySqlConnectionStringBuilder(configuration.GetConnectionString("DefaultConnection") ?? "");
        if (!IsAcceptanceDatabase(connection))
            throw new InvalidOperationException("SYNTHETIC_OTP_DATABASE_REJECTED");

        var emails = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var email in options.SyntheticEmails)
            {
                if (email != EmailAddressIdentity.LookupKey(email) || !emails.Add(email))
                    throw new InvalidOperationException("SYNTHETIC_OTP_ALLOWLIST_REJECTED");
            }
        }
        catch (CaseAccessException)
        {
            throw new InvalidOperationException("SYNTHETIC_OTP_ALLOWLIST_REJECTED");
        }

        string[] expected = hybrid ? [ParentOtpDeliveryPolicy.Synthetic07] :
            [ParentOtpDeliveryPolicy.Synthetic07, ParentOtpDeliveryPolicy.Synthetic11];
        if (!emails.SetEquals(expected) ||
            !Path.IsPathFullyQualified(options.SyntheticMailboxDirectory))
            throw new InvalidOperationException("SYNTHETIC_OTP_MAILBOX_CONFIGURATION_REJECTED");

        var directory = new DirectoryInfo(options.SyntheticMailboxDirectory);
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is not { } owner || !directory.Exists || !DirectoryIsPrivate(directory, owner))
            throw new InvalidOperationException("SYNTHETIC_OTP_MAILBOX_ACCESS_REJECTED");

        return new(directory.FullName, emails);
    }

    internal static bool IsAcceptanceDatabase(MySqlConnectionStringBuilder connection) =>
        connection.Port == 33377 && Questionnaires.SyntheticQuestionnaireImport.IsApprovedTarget(connection) &&
        connection.Database == "earlycare_parent_acceptance_d7965899" && connection.UserID == "synthetic_preview_app";

    internal async Task DeliverAsync(string email, string code, string challengeId, DateTimeOffset expiresAt, CancellationToken ct)
    {
        var normalized = EmailAddressIdentity.LookupKey(email);
        if (!OperatingSystem.IsWindows() || !emails.Contains(normalized))
            throw ParentOtpDeliveryPolicy.Unavailable();

        var recipient = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var destination = Path.Combine(directory, Convert.ToHexString(recipient) + ".dpapi");
        var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(new { Email = normalized, ChallengeId = challengeId, Code = code, ExpiresAt = expiresAt });
        try
        {
            var protectedBytes = ProtectedData.Protect(plaintext, recipient, DataProtectionScope.CurrentUser);
            await File.WriteAllBytesAsync(temporary, protectedBytes, ct);
            File.Move(temporary, destination, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw ParentOtpDeliveryPolicy.Unavailable();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool DirectoryIsPrivate(DirectoryInfo directory, SecurityIdentifier owner)
    {
        for (DirectoryInfo? part = directory; part is not null; part = part.Parent)
            if ((part.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;

        var acl = directory.GetAccessControl();
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
        return acl.AreAccessRulesProtected && owner.Equals(acl.GetOwner(typeof(SecurityIdentifier))) &&
            rules.Length == 1 && rules[0].IdentityReference.Equals(owner) &&
            rules[0].AccessControlType == AccessControlType.Allow &&
            (rules[0].InheritanceFlags & InheritanceFlags.ObjectInherit) != 0;
    }
}
