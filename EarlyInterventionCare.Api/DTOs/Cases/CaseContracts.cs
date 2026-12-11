using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
namespace EarlyInterventionCare.Api.DTOs.Cases;
public class CaseInput
{
    [Required, StringLength(100)] public string ChildName { get; init; } = "";
    [Required, StringLength(10), RegularExpression("^[A-Z][12][0-9]{8}$")] public string NationalId { get; init; } = "";
    [StringLength(300)] public string? Address { get; init; }
    public DateOnly BirthDate { get; init; }
    [Required, RegularExpression("^(MALE|FEMALE|UNKNOWN)$")] public string Sex { get; init; } = "UNKNOWN";
}
public sealed class CaseCreateInput : CaseInput
{
    public PrimaryContactInput? PrimaryContact { get; init; }
    public ExistingPrimaryContactInput? ExistingPrimaryContact { get; init; }
}
public sealed class ExistingPrimaryContactInput
{
    public Guid GuardianId { get; init; }
    [Required] public uint? Revision { get; init; }
    [Required, RegularExpression("^(FATHER|MOTHER|GRANDPARENT|RELATIVE|GUARDIAN|CAREGIVER|OTHER)$")]
    public string Relationship { get; init; } = "";
}
public sealed class PrimaryContactInput
{
    [Required, StringLength(100)] public string DisplayName { get; init; } = "";
    [Required] public string Phone { get; init; } = "";
    [StringLength(254)] public string? Email { get; init; }
    [Required, RegularExpression("^(FATHER|MOTHER|GRANDPARENT|RELATIVE|GUARDIAN|CAREGIVER|OTHER)$")]
    public string Relationship { get; init; } = "";
}
public sealed record CaseDto(Guid CaseId, string CaseCode, string ChildName, DateOnly BirthDate, string Sex, string? NationalId, string? Address, string CaseStatus, uint Revision, DateTime CreatedAtUtc, DateTime UpdatedAtUtc,
    GuardianDto? PrimaryContact = null);

public sealed class CaseSearchQuery
{
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string Filter { get; init; } = "all";
    public string? Search { get; init; }
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string Sort { get; init; } = "default";
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

public sealed record CaseSearchPage(IReadOnlyList<CaseDto> Items, int TotalCount, int Page, int PageSize);
public sealed record GuardianDto(Guid GuardianId, string DisplayName, string Phone, string? Email, string Relationship, bool IsPrimaryContact, string LinkStatus, uint Revision);

public sealed record GuardianDirectoryDto(Guid GuardianId, string DisplayName, string Phone, string? Email, uint Revision);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CaseUpdateInput
{
    private string? address;

    [Required, StringLength(100)] public string? ChildName { get; init; }
    [Required] public DateOnly? BirthDate { get; init; }
    [Required, RegularExpression("^(MALE|FEMALE|UNKNOWN)$")] public string? Sex { get; init; }
    [Required] public uint? Revision { get; init; }

    [StringLength(300)]
    public string? Address
    {
        get => address;
        init
        {
            address = value;
            HasAddress = true;
        }
    }

    [JsonIgnore] public bool HasAddress { get; private init; }
    public bool ClearAddress { get; init; }
}

public sealed record PrimaryParentBindingStatusDto(Guid CaseId, Guid? PrimaryGuardianId, string BindingStatus);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PrimaryContactUpdateInput
{
    [Required] public uint? CaseRevision { get; init; }
    [Required] public uint? GuardianRevision { get; init; }
    [Required] public string Relationship { get; init; } = "";
    [StringLength(100)] public string? DisplayName { get; init; }
    [StringLength(30)] public string? Phone { get; init; }
    [StringLength(254)] public string? Email { get; init; }
}
