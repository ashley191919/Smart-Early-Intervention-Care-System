using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Development;
using EarlyInterventionCare.Api.Services.Cases;
using EarlyInterventionCare.Api.Services.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EarlyInterventionCare.Api.ParentModule;

public sealed record TeacherParticipationInput(Guid ConsentId, string ExpectedParticipation, string TeacherParticipation);
public sealed record ParentTeacherInvitationInput(Guid[] TaskIds);

// All mutations serialize on the Case, followed by grants and tasks. No raw codes are persisted.
public sealed class ParentTeacherService(ApplicationDbContext db, ParentActorProvider actors,
    ParentConsentService consent, IOptions<ParentMvpOptions> options, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static CaseAccessException Error(string code, int status, string message) => new(code, status, message);
    private static byte[] Hash(string value) => SHA256.HashData(Encoding.ASCII.GetBytes(value));
    public static bool IsCode(string? code) => code is { Length: 34 } && code.StartsWith("T-") && code[2..].All(Uri.IsHexDigit);
    public static bool IsSession(string? token) => token is { Length: 64 } && token.All(Uri.IsHexDigit);
    private void Enabled()
    {
        if (!options.Value.Enabled) throw Error("PARENT_ACCESS_NOT_INTEGRATED", 503, "服務暫時無法使用。");
    }
    private async Task LockCase(Guid caseId, CancellationToken ct)
    {
        await db.Cases.FromSqlInterpolated($"SELECT * FROM cases WHERE case_id = {caseId.ToString()} FOR UPDATE").ToListAsync(ct);
    }
    private async Task<ParentConsentRecord> ParentAccess(ClaimsPrincipal principal, Guid caseId, CancellationToken ct)
    {
        var actor = await actors.ResolveAsync(principal, ct);
        return await consent.RequireAsync(actor, caseId, ct);
    }
    public async Task<object> ContextAsync(ClaimsPrincipal principal, Guid caseId, CancellationToken ct)
    {
        Enabled();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockCase(caseId, ct);
        var record = await ParentAccess(principal, caseId, ct);
        var allowed = options.Value.TeacherTaskIds;
        var dynamicTasks = options.Value.UseDynamicQuestionnaireTasks;
        var tasks = await (from task in db.QuestionnaireTasks.AsNoTracking()
                           join version in db.QuestionnaireVersions on task.QuestionnaireVersionId equals version.QuestionnaireVersionId
                           join form in db.Questionnaires on task.QuestionnaireId equals form.QuestionnaireId
                           where task.CaseId == caseId && task.RespondentRole == "TEACHER" && (dynamicTasks ? task.CaseId != CoreDevelopmentSeed.CaseId : allowed.Contains(task.TaskId))
                               && version.RespondentRole == "TEACHER" && version.VersionStatus == "PUBLISHED"
                               && version.QuestionnaireId == task.QuestionnaireId && task.TaskStatus != "CANCELLED"
                           orderby task.TaskId
                           select new { task.TaskId, task.QuestionnaireVersionId, form.Title, Completed = task.TaskStatus == "SUBMITTED" }).ToListAsync(ct);
        await tx.CommitAsync(ct);
        // Completion only. No teacher answers, scores, drafts or observations.
        return new { record.ConsentId, record.TeacherParticipation, Tasks = tasks };
    }
    public async Task<object> ParticipationAsync(ClaimsPrincipal principal, Guid caseId, TeacherParticipationInput input, CancellationToken ct)
    {
        Enabled();
        if (input.TeacherParticipation is not ("AGREED" or "DECLINED") ||
            input.ExpectedParticipation is not ("AGREED" or "DECLINED" or "UNDECIDED"))
            throw Error("INVALID_INPUT", 400, "請確認教師參與選項。");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockCase(caseId, ct);
        var current = await ParentAccess(principal, caseId, ct);
        if (current.ConsentId != input.ConsentId || (current.TeacherParticipation != input.ExpectedParticipation && current.TeacherParticipation != input.TeacherParticipation))
            throw Error("CONSENT_CONFLICT", 409, "同意選項已變更，請重新載入。");
        if (current.TeacherParticipation != input.TeacherParticipation)
        {
            var tracked = await db.Set<ParentConsentRecord>().SingleAsync(r => r.ConsentId == current.ConsentId, ct);
            var previous = tracked.TeacherParticipation;
            tracked.TeacherParticipation = input.TeacherParticipation;
            await RevokeAsync(current.ConsentId, null, ct);
            db.AuditLogs.Add(new AuditRecord { EventId = Guid.NewGuid(), OccurredAtUtc = Now,
                ActorType = "Parent", ActorId = current.ActorUserId.ToString(), Action = $"TeacherParticipation.{previous}.{input.TeacherParticipation}",
                ResourceType = "Consent", ResourceId = current.ConsentId.ToString(), Result = "Success", RequestCorrelationId = Guid.NewGuid().ToString() });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new { current.ConsentId, TeacherParticipation = input.TeacherParticipation };
    }
    private async Task RevokeAsync(Guid? consentId, Guid? caseId, CancellationToken ct)
    {
        var grants = await db.TeacherGrants.Where(g => !g.IsDevelopment && g.GrantStatus == "ACTIVE" &&
            (consentId != null ? g.ConsentReferenceId == consentId : g.CaseId == caseId)).OrderBy(g => g.GrantId).ToListAsync(ct);
        foreach (var grant in grants)
        {
            grant.GrantStatus = "REVOKED"; grant.RevokedAtUtc = Now;
            var sessions = await db.TeacherSessions.Where(s => s.GrantId == grant.GrantId).ToListAsync(ct);
            foreach (var session in sessions) { session.SessionStatus = "REVOKED"; session.RevokedAtUtc = Now; session.ReceiptExpiresAtUtc = null; }
        }
    }
    public async Task<object> IssueAsync(ClaimsPrincipal principal, Guid caseId, ParentTeacherInvitationInput input, string origin, CancellationToken ct)
    {
        Enabled();
        if (input.TaskIds is not { Length: > 0 and <= 20 } || input.TaskIds.Distinct().Count() != input.TaskIds.Length ||
            (options.Value.UseDynamicQuestionnaireTasks ? caseId == CoreDevelopmentSeed.CaseId :
                input.TaskIds.Any(id => !options.Value.TeacherTaskIds.Contains(id))))
            throw Error("INVALID_INPUT", 400, "請選擇已指派的教師問卷。");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockCase(caseId, ct);
        var record = await ParentAccess(principal, caseId, ct);
        if (record.TeacherParticipation != "AGREED") throw Error("TEACHER_CONSENT_REQUIRED", 403, "請先同意教師協助填寫。");
        var tasks = await (from task in db.QuestionnaireTasks
                           join version in db.QuestionnaireVersions on task.QuestionnaireVersionId equals version.QuestionnaireVersionId
                           where input.TaskIds.Contains(task.TaskId) && task.CaseId == caseId && task.RespondentRole == "TEACHER"
                               && (task.TaskStatus == "PENDING" || task.TaskStatus == "IN_PROGRESS")
                               && version.RespondentRole == "TEACHER" && version.VersionStatus == "PUBLISHED" && version.QuestionnaireId == task.QuestionnaireId
                           select task).ToListAsync(ct);
        if (tasks.Count != input.TaskIds.Length) throw Error("TASK_NOT_FOUND", 404, "找不到可邀請的教師問卷。");
        await RevokeAsync(null, caseId, ct); // A single responsible teacher for the Case.
        var code = "T-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var grant = new TeacherGrant { GrantId = Guid.NewGuid(), CaseId = caseId, RespondentRole = "TEACHER", CodeHash = Hash(code),
            GrantStatus = "ACTIVE", IssuedByUserId = record.ActorUserId, ConsentReferenceId = record.ConsentId, CreatedAtUtc = Now };
        db.Add(grant);
        foreach (var task in tasks) db.TeacherGrantTasks.Add(new() { GrantId = grant.GrantId, TaskId = task.TaskId, CaseId = caseId, RespondentRole = "TEACHER" });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        var invitation = TeacherInvitation.Generate(origin, code);
        return new { grant.GrantId, AuthorizationCode = code, TaskIds = input.TaskIds, InvitationUrl = invitation.Url, QrCodeDataUrl = invitation.QrImage };
    }
    // Called inside the same Case/grant/task transaction on every teacher operation.
    public async Task RequireGrantAsync(TeacherGrant grant, CancellationToken ct)
    {
        Enabled();
        if (grant.IsDevelopment || grant.IssuedByUserId is null || grant.ConsentReferenceId is null || grant.GrantStatus == "REVOKED")
            throw Error("GRANT_UNAVAILABLE", 401, "授權無效，請向家長取得新的邀請。");
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("userId", grant.IssuedByUserId.Value.ToString()),
            new Claim(ClaimTypes.Role, "PARENT"), new Claim("parent_auth", "email_otp") }, "TeacherGrant"));
        try
        {
            var record = await ParentAccess(principal, grant.CaseId, ct);
            if (record.ConsentId != grant.ConsentReferenceId || record.TeacherParticipation != "AGREED") throw Error("GRANT_UNAVAILABLE", 401, "教師授權已失效。");
            var links = await db.TeacherGrantTasks.AsNoTracking().Where(l => l.GrantId == grant.GrantId).ToListAsync(ct);
            if (links.Count == 0 || links.Any(l => l.CaseId != grant.CaseId || l.RespondentRole != "TEACHER" || !TaskInConfiguredScope(l)))
                throw Error("GRANT_UNAVAILABLE", 401, "教師授權已失效。");
            if (options.Value.UseDynamicQuestionnaireTasks)
            {
                var eligible = await (from link in db.TeacherGrantTasks
                                      join task in db.QuestionnaireTasks on link.TaskId equals task.TaskId
                                      join version in db.QuestionnaireVersions on task.QuestionnaireVersionId equals version.QuestionnaireVersionId
                                      where link.GrantId == grant.GrantId && task.CaseId == grant.CaseId &&
                                          task.RespondentRole == "TEACHER" && version.RespondentRole == "TEACHER" &&
                                          version.VersionStatus == "PUBLISHED" && version.QuestionnaireId == task.QuestionnaireId &&
                                          (task.TaskStatus == "PENDING" || task.TaskStatus == "IN_PROGRESS" || task.TaskStatus == "SUBMITTED")
                                      select link.TaskId).CountAsync(ct);
                if (eligible != links.Count) throw Error("GRANT_UNAVAILABLE", 401, "教師授權已失效。");
            }
        }
        catch (CaseAccessException) { throw Error("GRANT_UNAVAILABLE", 401, "教師授權已失效，請聯絡家長。"); }
    }
    private bool TaskInConfiguredScope(TeacherGrantTask link) => options.Value.UseDynamicQuestionnaireTasks
        ? link.CaseId != CoreDevelopmentSeed.CaseId
        : options.Value.TeacherTaskIds.Contains(link.TaskId);

    public async Task<string> VerifyAsync(string? code, CancellationToken ct)
    {
        Enabled(); code = code?.Trim().ToUpperInvariant();
        if (!IsCode(code)) throw Error("GRANT_UNAVAILABLE", 401, "授權碼無效或已失效。");
        var hash = Hash(code!);
        var caseId = await db.TeacherGrants.AsNoTracking().Where(g => g.CodeHash == hash && !g.IsDevelopment).Select(g => (Guid?)g.CaseId).SingleOrDefaultAsync(ct);
        if (caseId is null) throw Error("GRANT_UNAVAILABLE", 401, "授權碼無效或已失效。");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockCase(caseId.Value, ct);
        var grant = await db.TeacherGrants.SingleAsync(g => g.CodeHash == hash, ct);
        await RequireGrantAsync(grant, ct);
        var tasks = await (from link in db.TeacherGrantTasks join task in db.QuestionnaireTasks on link.TaskId equals task.TaskId
                           where link.GrantId == grant.GrantId select task).ToListAsync(ct);
        if (grant.GrantStatus != "ACTIVE" || tasks.Any(t => t.TaskStatus == "CANCELLED" || t.CaseId != grant.CaseId || t.RespondentRole != "TEACHER") ||
            !tasks.Any(t => t.TaskStatus is "PENDING" or "IN_PROGRESS")) throw Error("GRANT_UNAVAILABLE", 401, "授權碼無效或已失效。");
        var active = await db.TeacherSessions.Where(s => s.GrantId == grant.GrantId && s.SessionStatus == "ACTIVE").ToListAsync(ct);
        foreach (var s in active) { s.SessionStatus = "REVOKED"; s.RevokedAtUtc = Now; }
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.TeacherSessions.Add(new() { SessionHash = Hash(token), GrantId = grant.GrantId, SessionStatus = "ACTIVE", CreatedAtUtc = Now, LastSeenAtUtc = Now, SessionExpiresAtUtc = Now.AddHours(8) });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return token;
    }
    public async Task<WorkspaceTask> WorkspaceAsync(string? token, CancellationToken ct)
    {
        if (!IsSession(token)) throw Error("SESSION_REQUIRED", 401, "請先驗證教師授權碼。");
        var store = new Services.Questionnaires.EfTeacherQuestionnaireStore(db);
        await using var tx = await store.OpenAsync(Hash(token!), ct) ?? throw Error("SESSION_REQUIRED", 401, "請先驗證教師授權碼。");
        var grant = tx.Grant;
        if (grant is null || tx.Session is not { SessionStatus: "ACTIVE" } || tx.Session.SessionExpiresAtUtc <= Now || grant.GrantStatus != "ACTIVE")
            throw Error("GRANT_UNAVAILABLE", 401, "教師授權已失效。");
        await RequireGrantAsync(grant, ct);
        if (tx.Tasks.Any(t => t.Task is null || t.Task.CaseId != grant.CaseId || t.Task.RespondentRole != "TEACHER" || t.Task.TaskStatus == "CANCELLED"))
            throw Error("GRANT_UNAVAILABLE", 401, "教師授權已失效。");
        var forms = new List<WorkspaceQuestionnaire>();
        foreach (var entry in tx.Tasks.Where(t => t.Task!.TaskStatus is "PENDING" or "IN_PROGRESS"))
        {
            var task = entry.Task!;
            var version = await tx.FindVersionAsync(task.QuestionnaireVersionId, ct);
            if (version is null || version.RespondentRole != "TEACHER" || version.QuestionnaireId != task.QuestionnaireId)
                throw Error("TASK_NOT_FOUND", 404, "找不到問卷。");
            var form = await db.Questionnaires.AsNoTracking().SingleAsync(f => f.QuestionnaireId == task.QuestionnaireId, ct);
            var mapped = TeacherWorkspaceService.Map(task, version, form.QuestionnaireCode);
            forms.Add(options.Value.UseDynamicQuestionnaireTasks ? mapped with { Id = task.TaskId.ToString() } : mapped);
        }
        if (forms.Count == 0) throw Error("GRANT_UNAVAILABLE", 401, "指定問卷已完成。");
        var child = await db.Cases.AsNoTracking().SingleAsync(c => c.CaseId == grant.CaseId, ct);
        return new(grant.GrantId, forms[0].TaskId, grant.GrantStatus,
            new(child.CaseId.ToString(), child.ChildName[..1] + "○○", child.Sex, Math.Max(0, DateTime.UtcNow.Year - child.BirthDate.Year), child.CaseCode), forms.ToArray(), "");
    }
    public async Task LogoutAsync(string? token, CancellationToken ct)
    {
        if (!IsSession(token)) return;
        var store = new Services.Questionnaires.EfTeacherQuestionnaireStore(db);
        await using var tx = await store.OpenAsync(Hash(token!), ct);
        if (tx?.Session is null || tx.Grant is not { IsDevelopment: false }) return;
        tx.Session.SessionStatus = "REVOKED"; tx.Session.RevokedAtUtc = Now; tx.Session.ReceiptExpiresAtUtc = null;
        await tx.CommitAsync(ct);
    }
}
