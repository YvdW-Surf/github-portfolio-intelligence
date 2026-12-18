using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

public sealed record SettingView(string Key, string Label, string Description, string Value, string Inherited, bool IsOverridden);

public class SettingService(IPortfolioDb db, TimeProvider clock)
{
    /// <summary>Settings as they apply globally, or to one organisation with what it would inherit.</summary>
    public async Task<IReadOnlyList<SettingView>> ListAsync(long? organisationId, CancellationToken ct)
    {
        var stored = await db.Settings.AsNoTracking().Where(s => s.OrganisationId == null || s.OrganisationId == organisationId).ToListAsync(ct);
        return [.. SettingCatalogue.All.Where(d => organisationId is null || d.OrganisationCanOverride).Select(d => new SettingView(
            d.Key, d.Label, d.Description, SettingCatalogue.Resolve(d, stored, organisationId),
            organisationId is null ? d.Default : SettingCatalogue.Resolve(d, stored, null),
            stored.Any(s => s.Key == d.Key && s.OrganisationId == organisationId)))];
    }

    /// <summary>Stores a value, or restores the inherited one when <paramref name="value"/> is null.</summary>
    public Task<IReadOnlyList<SettingView>> SetAsync(long actorId, string key, long? organisationId, string? value, CancellationToken ct) =>
        db.ExclusiveAsync("settings", async () =>
        {
            var definition = SettingCatalogue.Find(key) ?? throw new RuleException("Unknown setting.", RuleError.NotFound);
            if (organisationId is not null && !definition.OrganisationCanOverride) throw new RuleException("This setting applies to all organisations.");
            var organisation = organisationId is null ? null
                : await db.Organisations.SingleOrDefaultAsync(o => o.Id == organisationId, ct) ?? throw new RuleException("Organisation not found.", RuleError.NotFound);
            value = value?.Trim();
            if (value is not null && definition.Validate(value) is { } problem) throw new RuleException(problem);

            var current = await db.Settings.SingleOrDefaultAsync(s => s.Key == key && s.OrganisationId == organisationId, ct);
            var old = current?.Value;
            if (old == value) return await ListAsync(organisationId, ct);
            if (value is null) db.Settings.Remove(current!);
            else if (current is null) db.Settings.Add(new Setting { Key = key, OrganisationId = organisationId, Value = value });
            else current.Value = value;
            db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "setting.update", organisation is null ? key : $"{key} ({organisation.Login})", old, value));
            await db.SaveChangesAsync(ct);
            await CheckThresholdsAsync(organisationId, ct);
            return await ListAsync(organisationId, ct);
        }, ct);

    /// <summary>A global change can also break an organisation that overrides only one of the two values.</summary>
    private async Task CheckThresholdsAsync(long? organisationId, CancellationToken ct)
    {
        var stored = await db.Settings.AsNoTracking().ToListAsync(ct);
        IEnumerable<long?> scopes = organisationId is null ? stored.Select(s => s.OrganisationId).Append(null).Distinct() : [organisationId];
        int Months(string key, long? scope) => int.Parse(SettingCatalogue.Resolve(SettingCatalogue.Find(key)!, stored, scope));
        if (scopes.Any(s => Months(SettingCatalogue.StaleWarningMonths, s) > Months(SettingCatalogue.StaleCriticalMonths, s)))
            throw new RuleException("The warning must not come later than the critical threshold, globally or in an organisation.");
    }
}
