using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.PlatformFees;

namespace SmartNutrition.Admin;

/// <summary>
/// FR-077 (BR-114): the acting System Administrator. Created only from the validated access token (the "sub" of a
/// Supabase JWT accepted by the API), never from a request body, so no caller can name another account as the actor.
/// Whether that account is still an Admin is checked again against the database on every recording.
/// </summary>
public sealed class AdminActor
{
    private AdminActor(Guid userId) => UserId = userId;

    public Guid UserId { get; }

    public static bool TryFrom(ClaimsPrincipal principal, out AdminActor actor)
    {
        actor = null!;
        if (!ApplicationRoleResolver.TryGetUserId(principal, out var userId) || userId == Guid.Empty)
        {
            return false;
        }

        actor = new AdminActor(userId);
        return true;
    }

    // In-memory tests only (no JWT pipeline). Production code obtains actors through TryFrom.
    internal static AdminActor ForTests(Guid userId) => new(userId);
}

/// <summary>One administrative change to record. Values hold only the changed, non-sensitive fields.</summary>
public sealed record AdminAuditEntryRequest(
    string Action,
    string ResourceType,
    string? ResourceId,
    JsonObject? Before,
    JsonObject? After);

public sealed record AdminAuditRecorded(Guid AuditEntryId, string Action, string ResourceType, string? ResourceId, DateTime OccurredAt);

/// <summary>
/// Server-side checks applied before the database sees an entry. They mirror the database (BR-114: action pattern,
/// resource types, JSON objects, 16384-byte limit, credential-like keys) and add what the database cannot judge:
/// personal or medical fields and credential-looking values are never written to the audit trail.
/// </summary>
public static class AdminAuditValidator
{
    private static readonly Regex Action = new(DomainRules.AdminAudit.ActionPattern, RegexOptions.CultureInvariant);

    private static readonly Regex SensitiveKey =
        new(DomainRules.AdminAudit.SensitiveKeyPattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Personal and medical fields of a person (NFR-005) that an administrative audit entry never needs: contact
    /// details, date of birth, body measurements, health conditions and clinical notes. Catalog fields such as a
    /// food's FatG, allergens or a clinic's address stay recordable.
    /// </summary>
    internal const string PersonalKeyPattern =
        "(email|phone|birth|medical|diagnos|medication|symptom|condition|weight|height|bmi|body_?fat|waist|clinical|"
        + "health_?(record|data|history|note)|notes?$)";

    private static readonly Regex PersonalKey =
        new(PersonalKeyPattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // A JWT (three base64url segments starting with eyJ), a bearer header, or a provider secret key.
    private static readonly Regex CredentialValue = new(
        @"(\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.|^\s*bearer\s+\S|\bsk[-_](live|test|proj|ant)[-_A-Za-z0-9]{8,})",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static IReadOnlyDictionary<string, string[]> Validate(AdminAuditEntryRequest request)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(request.Action)
            || request.Action.Length > DomainRules.AdminAudit.MaxActionLength
            || !Action.IsMatch(request.Action))
        {
            errors["action"] = ["Use a lower-case dotted action name such as user.suspend."];
        }

        if (!DomainRules.AdminAudit.ResourceTypes.Contains(request.ResourceType, StringComparer.Ordinal))
        {
            errors["resourceType"] = ["Unknown resource type."];
        }

        if (request.ResourceId is { } id
            && (id.Length == 0 || id.Length > DomainRules.AdminAudit.MaxResourceIdLength || id.Any(char.IsControl) || id != id.Trim()))
        {
            errors["resourceId"] = [$"Use 1 to {DomainRules.AdminAudit.MaxResourceIdLength} characters without surrounding spaces."];
        }

        if (request.Before is null && request.After is null)
        {
            errors["values"] = ["Record at least the before or the after values."];
        }

        foreach (var (name, values) in new[] { ("before", request.Before), ("after", request.After) })
        {
            if (values is null)
            {
                continue;
            }

            if (DatabaseTextBytes(values) > DomainRules.AdminAudit.MaxValuesBytes)
            {
                errors[name] = [$"Values are limited to {DomainRules.AdminAudit.MaxValuesBytes} bytes."];
            }
            else if (FindRefusal(values) is { } refusal)
            {
                errors[name] = [refusal];
            }
        }

        return errors;
    }

    /// <summary>
    /// An upper bound of octet_length(jsonb::text): PostgreSQL prints ": " and ", " where the compact form has one
    /// character, and the compact form escapes non-ASCII text (longer than the raw UTF-8 the database prints).
    /// </summary>
    internal static int DatabaseTextBytes(JsonObject values)
    {
        var compact = Encoding.UTF8.GetByteCount(values.ToJsonString());
        return compact + CountSeparators(values);
    }

    private static int CountSeparators(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Count * 2 + obj.Sum(pair => CountSeparators(pair.Value)),
        JsonArray array => array.Count + array.Sum(CountSeparators),
        _ => 0,
    };

    private static string? FindRefusal(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj)
                {
                    if (SensitiveKey.IsMatch(key))
                    {
                        return "Credentials such as passwords, tokens or keys are never recorded.";
                    }

                    if (PersonalKey.IsMatch(key))
                    {
                        return "Personal or medical details are never recorded in the audit log.";
                    }

                    if (FindRefusal(value) is { } nested)
                    {
                        return nested;
                    }
                }

                return null;
            case JsonArray array:
                return array.Select(FindRefusal).FirstOrDefault(refusal => refusal is not null);
            case JsonValue value when value.TryGetValue<string>(out var text) && CredentialValue.IsMatch(text):
                return "Credentials such as passwords, tokens or keys are never recorded.";
            default:
                return null;
        }
    }
}

/// <summary>
/// FR-077 (BR-114): records System Administrator changes in the permanent AdminAuditLog through the trusted backend.
/// Use <see cref="RecordAsync(UserDatabaseScope, AdminActor, AdminAuditEntryRequest, CancellationToken)"/> inside the
/// trusted transaction that makes the change, so the change and its audit entry commit or fail together. The actor's
/// stored role must be Admin in that same transaction; Regular Users, Dietitians and Clinic Administrators are refused
/// here and again by the database trigger. Nothing is ever updated or deleted.
/// </summary>
public sealed class AdminAuditService
{
    public static class Messages
    {
        public const string Forbidden = "Only a System Administrator can record administrative changes.";
        public const string Invalid = "The audit entry is not valid.";
        public const string Unavailable = "The audit log is unavailable. No change was recorded.";
        public const string CatalogRefused = "A catalog record was retired meanwhile. No change was recorded.";
    }

    /// <summary>The database's refusal codes (Scripts/ApplyAdminAuditLog.sql).</summary>
    public static class DatabaseCodes
    {
        public const string Permanent = "admin_audit_log_is_permanent";
        public const string RequiresTrustedBackend = "admin_audit_log_requires_trusted_backend";
        public const string RequiresSystemAdministrator = "admin_audit_log_requires_system_administrator";
        public const string SensitiveValue = "admin_audit_log_sensitive_value";
    }

    private const string CheckViolation = "23514";

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;

    public AdminAuditService(ITrustedDatabase trusted, TimeProvider clock)
    {
        _trusted = trusted;
        _clock = clock;
    }

    /// <summary>Records one entry in its own trusted transaction (for actions that change nothing else).</summary>
    public async Task<ClinicManagementResult<AdminAuditRecorded>> RecordAsync(
        AdminActor actor,
        AdminAuditEntryRequest request,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var result = await RecordAsync(scope, actor, request, cancellationToken);
            if (result.Outcome == ClinicManagementOutcome.Ok)
            {
                await scope.CommitAsync(cancellationToken);
            }

            // Any refusal leaves the transaction uncommitted; disposing the scope rolls it back.
            return result;
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or DbUpdateException or TimeoutException)
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    /// <summary>
    /// Records one entry inside the caller's trusted transaction. On any refusal the caller must not commit: a
    /// database refusal aborts the transaction, and an administrative change is never kept without its entry.
    /// </summary>
    public async Task<ClinicManagementResult<AdminAuditRecorded>> RecordAsync(
        UserDatabaseScope scope,
        AdminActor actor,
        AdminAuditEntryRequest request,
        CancellationToken cancellationToken)
    {
        var errors = AdminAuditValidator.Validate(request);
        if (errors.Count > 0)
        {
            return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
        }

        var db = scope.Db;
        if (!await PlatformFeeService.IsSystemAdminAsync(db, actor.UserId, cancellationToken))
        {
            return Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
        }

        // The database requires the declared actor (smartnutrition.actor_user_id / actor_role = Admin) to equal
        // ActorUserID; both come from the same server-side identity.
        await PlatformFeeActorSession.DeclareSystemAdminAsync(db, actor.UserId, cancellationToken);

        var entry = new AdminAuditEntry
        {
            AuditEntryID = Guid.NewGuid(),
            ActorUserID = actor.UserId,
            Action = request.Action,
            ResourceType = request.ResourceType,
            ResourceID = request.ResourceId,
            BeforeValues = request.Before?.ToJsonString(),
            AfterValues = request.After?.ToJsonString(),
            // The database replaces this with now(); in-memory tests keep the server clock.
            OccurredAt = _clock.GetUtcNow().UtcDateTime,
        };
        db.AdminAuditLog.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException postgres)
        {
            db.Entry(entry).State = EntityState.Detached;
            return postgres switch
            {
                { MessageText: DatabaseCodes.RequiresSystemAdministrator } => Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden),
                { MessageText: DatabaseCodes.SensitiveValue } or { SqlState: CheckViolation } => Fail(ClinicManagementOutcome.Invalid, Messages.Invalid),
                // A catalog retirement trigger refused the change saved with this entry (FR-077 Part 9E): the caller
                // decides how to explain it; nothing is kept.
                _ when CatalogAvailability.IsRetirementRefusal(exception) => Fail(ClinicManagementOutcome.Conflict, Messages.CatalogRefused),
                _ => Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable),
            };
        }

        if (db.Database.IsRelational())
        {
            // Read back the time the database recorded.
            entry.OccurredAt = await db.AdminAuditLog.AsNoTracking()
                .Where(item => item.AuditEntryID == entry.AuditEntryID)
                .Select(item => item.OccurredAt)
                .SingleAsync(cancellationToken);
        }

        return ClinicManagementResult<AdminAuditRecorded>.Ok(
            new AdminAuditRecorded(entry.AuditEntryID, entry.Action, entry.ResourceType, entry.ResourceID, entry.OccurredAt));
    }

    private static ClinicManagementResult<AdminAuditRecorded> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminAuditRecorded>.Fail(outcome, message, errors);
}
