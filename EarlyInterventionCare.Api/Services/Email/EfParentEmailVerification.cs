using System.Data;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EarlyInterventionCare.Api.Services.Email;

public sealed class ParentMvpOptions
{
    public bool Enabled { get; set; }
    public bool UseDynamicQuestionnaireTasks { get; set; }
    public string DeliveryMode { get; set; } = "Synthetic";
    public string ApprovedEmail { get; set; } = "";
    public string SyntheticEmail { get; set; } = "";
    public string[] SyntheticEmails { get; set; } = [];
    public string SyntheticMailboxDirectory { get; set; } = "";
    public string OtpHmacKey { get; set; } = "";
    public Guid[] TeacherTaskIds { get; set; } = [];
    public Guid[] AdditionalTaskIds { get; set; } = [];
    public Guid[] AllowedTaskIds => new[] { TaskId }.Concat(AdditionalTaskIds).Where(x => x != Guid.Empty).Distinct().ToArray();
    public Guid TaskId { get; set; }
}

public sealed record ParentEmailChallenge(string ChallengeId, DateTimeOffset ExpiresAtUtc, int ResendAfterSeconds);
public sealed record VerifiedParentEmail(string Email);
public interface IParentEmailVerification
{
    Task<ParentEmailChallenge> RequestAsync(string email, CancellationToken ct = default);
    Task<VerifiedParentEmail?> VerifyAsync(string challengeId, string code, CancellationToken ct = default);
}

public static class EmailAddressIdentity
{
    public static string Normalize(string? email)
    {
        var text = email?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 254 || text.Any(char.IsControl) ||
            !MailAddress.TryCreate(text, out var address) || address.Address != text || address.DisplayName.Length != 0)
            throw new CaseAccessException("INVALID_EMAIL", 400, "請輸入有效的電子郵件地址。");
        var at = text.LastIndexOf('@');
        return text[..(at + 1)] + text[(at + 1)..].ToLowerInvariant();
    }

    public static string LookupKey(string? email) => Normalize(email).ToLowerInvariant();
}

public interface IParentOtpDelivery
{
    Task DeliverAsync(string email, string code, CancellationToken ct);

    Task DeliverChallengeAsync(string email, string code, string challengeId, DateTimeOffset expiresAt,
        CancellationToken ct) => DeliverAsync(email, code, ct);
}

// A local in-process harness can inspect its one-use mailbox.
public sealed class SyntheticParentOtpDelivery : IParentOtpDelivery
{
    private readonly SyntheticOtpMailbox? mailbox;
    private string? code;

    public SyntheticParentOtpDelivery() { }
    internal SyntheticParentOtpDelivery(SyntheticOtpMailbox? mailbox) => this.mailbox = mailbox;

    public Task DeliverChallengeAsync(string email, string value, string challengeId, DateTimeOffset expiresAt,
        CancellationToken ct) => mailbox is null
        ? DeliverAsync(email, value, ct)
        : mailbox.DeliverAsync(email, value, challengeId, expiresAt, ct);

    public Task DeliverAsync(string email, string value, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!email.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase))
            throw new CaseAccessException("EMAIL_LOGIN_UNAVAILABLE", 503, "登入服務暫時無法使用。");
        Interlocked.Exchange(ref code, value);
        return Task.CompletedTask;
    }

    public string? TakeForTest() => Interlocked.Exchange(ref code, null);
}

public sealed class EfParentEmailVerification(ApplicationDbContext db, IOptions<ParentMvpOptions> options,
    IParentOtpDelivery delivery, TimeProvider clock) : IParentEmailVerification
{
    public async Task<ParentEmailChallenge> RequestAsync(string email, CancellationToken ct)
    {
        var key = SigningKey();
        try
        {
            var normalized = EmailAddressIdentity.LookupKey(email);
            if (!ParentOtpDeliveryPolicy.IsAllowed(options.Value, normalized)) throw Error("EMAIL_LOGIN_UNAVAILABLE", 503);
            var now = clock.GetUtcNow();
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            var row = new ParentEmailOtpChallenge
            {
                ChallengeId = id, Email = email, NormalizedEmail = normalized, CreatedAtUtc = now.UtcDateTime,
                ExpiresAtUtc = now.AddMinutes(5).UtcDateTime, CodeHash = Digest(key, id, code)
            };
            await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
            {
                if (await db.ParentEmailOtpChallenges.AnyAsync(x => x.NormalizedEmail == normalized &&
                    x.CreatedAtUtc > now.AddMinutes(-1).UtcDateTime, ct)) throw Error("OTP_RATE_LIMITED", 429);
                var previous = await db.ParentEmailOtpChallenges.Where(x => x.NormalizedEmail == normalized &&
                    x.ConsumedAtUtc == null && x.ExpiresAtUtc > now.UtcDateTime).ToListAsync(ct);
                foreach (var active in previous)
                    active.ConsumedAtUtc = now.UtcDateTime;
                db.Add(row);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            await delivery.DeliverChallengeAsync(email, code, id, now.AddMinutes(5), ct);
            row.SentAtUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
            return new(id, now.AddMinutes(5), 60);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public async Task<VerifiedParentEmail?> VerifyAsync(string challengeId, string code, CancellationToken ct)
    {
        if (challengeId is not { Length: 64 } || !challengeId.All(char.IsAsciiHexDigit) ||
            code is not { Length: 6 } || !code.All(char.IsAsciiDigit)) return null;
        var key = SigningKey();
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var row = await db.ParentEmailOtpChallenges.SingleOrDefaultAsync(x => x.ChallengeId == challengeId, ct);
            var now = clock.GetUtcNow().UtcDateTime;
            if (row is null || !ParentOtpDeliveryPolicy.IsAllowed(options.Value, row.NormalizedEmail) ||
                row.SentAtUtc == null || row.ConsumedAtUtc != null || row.ExpiresAtUtc <= now || row.Attempts >= 5)
                return null;
            row.Attempts++;
            var valid = CryptographicOperations.FixedTimeEquals(row.CodeHash, Digest(key, challengeId, code));
            if (valid || row.Attempts >= 5) row.ConsumedAtUtc = now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return valid ? new(row.Email) : null;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private byte[] SigningKey()
    {
        var o = options.Value;
        if (!o.Enabled)
            throw Error("EMAIL_LOGIN_UNAVAILABLE", 503);
        try
        {
            var key = Convert.FromBase64String(o.OtpHmacKey);
            if (key.Length == 32) return key;
            CryptographicOperations.ZeroMemory(key);
        }
        catch (FormatException) { }
        throw Error("EMAIL_LOGIN_UNAVAILABLE", 503);
    }

    private static byte[] Digest(byte[] key, string id, string code) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(id + ":" + code));
    private static CaseAccessException Error(string code, int status) =>
        new(code, status, "登入服務暫時無法使用，請稍後再試。");
}
