
namespace EarlyInterventionCare.Api.Data.Entities;

// The OTP verifier persists a keyed digest, while the HMAC key remains outside the database.
public sealed class ParentEmailOtpChallenge
{
    public string ChallengeId { get; set; } = "";
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public byte[] CodeHash { get; set; } = [];
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public DateTime? ConsumedAtUtc { get; set; }
    public uint Attempts { get; set; }
}
