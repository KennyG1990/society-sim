namespace SocietySim.Hosting;

public sealed record UtilityView(string UtilityId, string Site, string Kind, int Capacity,
    int AvailableCapacity, int OutageCount, long MaintenanceCost, long MaintenanceSpent);

public sealed record FacilityView(string FacilityId, string Site, string Kind, int Capacity, int StaffMin,
    string[] Staff, string[] Enrolled, int ServedCount, int MissedCount, bool ReliefNeeded)
{
    public long? Fee { get; init; }
}

public sealed record MarketZoneView(string Site, int MaxConcessions);

internal sealed partial class Institution
{
    private sealed class UtilityState(string utilityId, string group, string site, string kind, int capacity, long maintenanceCost)
    {
        internal readonly string UtilityId = utilityId;
        internal readonly string Group = group;
        internal readonly string Site = site;
        internal readonly string Kind = kind;
        internal readonly int Capacity = capacity;
        internal readonly long MaintenanceCost = maintenanceCost;
        internal int Degraded;
        internal int OutageCount;
        internal long MaintenanceSpent;

        internal UtilityView View() => new(UtilityId, Site, Kind, Capacity, Capacity - Degraded,
            OutageCount, MaintenanceCost, MaintenanceSpent);
    }

    private sealed class FacilityState(string facilityId, string group, string site, string kind, int capacity, int staffMin, long fee)
    {
        internal readonly string FacilityId = facilityId;
        internal readonly string Group = group;
        internal readonly string Site = site;
        internal readonly string Kind = kind;
        internal readonly int Capacity = capacity;
        internal readonly int StaffMin = staffMin;
        internal readonly long Fee = fee;
        internal readonly HashSet<string> Staff = new(StringComparer.Ordinal);
        internal readonly HashSet<string> Enrolled = new(StringComparer.Ordinal);
        internal int ServedCount;
        internal int MissedCount;
        internal int ConsecutiveMissed;

        internal bool ReliefNeeded => Staff.Count < StaffMin || ConsecutiveMissed >= 2;

        internal FacilityView View() => new(FacilityId, Site, Kind, Capacity, StaffMin,
            Staff.Order(StringComparer.Ordinal).ToArray(),
            Enrolled.Order(StringComparer.Ordinal).ToArray(),
            ServedCount, MissedCount, ReliefNeeded)
        {
            Fee = Fee > 0 ? Fee : null
        };
    }

    private readonly Dictionary<string, UtilityState> utilities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FacilityState> facilities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Group, int MaxConcessions)> marketZones = new(StringComparer.Ordinal);

    internal bool HasGroupAccount(string account) =>
        groups.Values.Any(g => g.Account == account);

    internal bool HasFacilityStaffRole(string group, string actor) =>
        facilities.Values.Any(f => f.Group == group && f.Staff.Contains(actor));

    internal bool HasActiveFacilityStaffRole(string actor) =>
        facilities.Values.Any(f => !groups[f.Group].Closed && f.Staff.Contains(actor));

    internal bool HasFacilityRoleInGroup(string group, string actor) =>
        facilities.Values.Any(f => f.Group == group && !groups[f.Group].Closed && (f.Staff.Contains(actor) || f.Enrolled.Contains(actor)));

    internal bool HasFacilityRole(string actor) =>
        facilities.Values.Any(f => !groups[f.Group].Closed && (f.Staff.Contains(actor) || f.Enrolled.Contains(actor)));

    internal bool HasActiveInfrastructure(string group) =>
        utilities.Values.Any(u => u.Group == group && u.Degraded > 0) ||
        facilities.Values.Any(f => f.Group == group && (f.Staff.Count > 0 || f.Enrolled.Count > 0)) ||
        marketZones.Values.Any(z => z.Group == group);

    internal int? MarketConcessionLimit(string site) =>
        marketZones.TryGetValue(site, out var zone) ? zone.MaxConcessions : null;

    private UtilityView[]? ViewUtilities(string group)
    {
        var list = utilities.Values.Where(u => u.Group == group)
            .OrderBy(u => u.UtilityId, StringComparer.Ordinal).Select(u => u.View()).ToArray();
        return list.Length == 0 ? null : list;
    }

    private FacilityView[]? ViewFacilities(string group)
    {
        var list = facilities.Values.Where(f => f.Group == group)
            .OrderBy(f => f.FacilityId, StringComparer.Ordinal).Select(f => f.View()).ToArray();
        return list.Length == 0 ? null : list;
    }

    private MarketZoneView[]? ViewMarketZones(string group)
    {
        var list = marketZones.Where(kv => kv.Value.Group == group)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new MarketZoneView(kv.Key, kv.Value.MaxConcessions)).ToArray();
        return list.Length == 0 ? null : list;
    }

    private void ApplyInfrastructure(CivicAct e, Assembly body, Social social, AccountLedger bank,
        Behavior? behavior, bool mandated, bool replay)
    {
        string who = e.ActorId, other = e.Other ?? "", reference = e.Reference ?? "";
        switch (e.Kind)
        {
            case "defineUtility":
                Check(mandated && !body.Dependents.Contains(who) && ModuleCatalog.ValidId(e.UtilityId) &&
                    ModuleCatalog.ValidId(e.Site) && ModuleCatalog.ValidId(e.Service) &&
                    e.Units is >= 1 and <= 1_000_000 && e.Amount >= 0 && !utilities.ContainsKey(e.UtilityId!));
                utilities.Add(e.UtilityId!, new(e.UtilityId!, e.Group, e.Site!, e.Service!, e.Units!.Value, e.Amount));
                break;

            case "recordOutage":
            {
                UtilityState? u = null;
                Check(ModuleCatalog.ValidId(e.UtilityId) && utilities.TryGetValue(e.UtilityId!, out u) &&
                    u!.Group == e.Group && (mandated || body.Staff.Contains(who)) &&
                    e.Units is >= 1 && e.Units.Value <= u.Capacity - u.Degraded);
                u!.Degraded += e.Units!.Value;
                u.OutageCount++;
                break;
            }

            case "maintainUtility":
            {
                UtilityState? u = null;
                Check(mandated && !body.Dependents.Contains(who) && ModuleCatalog.ValidId(e.UtilityId) &&
                    utilities.TryGetValue(e.UtilityId!, out u) && u!.Group == e.Group && u.Degraded > 0 &&
                    social.Member(e.Group, other) && body.Staff.Contains(other) && !shifts.Contains((other, e.Tick)) &&
                    e.Amount > 0 && e.Amount >= u.MaintenanceCost);
                behavior?.RequireAvailable(other, u!.Site);
                if (!replay) Check(bank.Balance(body.Account).Amount - GroupReserved(e.Group) >= e.Amount);
                bank.Settle("council", e.EventId, body.Account, other, e.Amount, replay: replay);
                u!.Degraded = 0;
                u.MaintenanceSpent = checked(u.MaintenanceSpent + e.Amount);
                shifts.Add((other, e.Tick));
                break;
            }

            case "openFacility":
                Check(mandated && !body.Dependents.Contains(who) && ModuleCatalog.ValidId(e.FacilityId) &&
                    ModuleCatalog.ValidId(e.Site) && ModuleCatalog.ValidId(e.Service) &&
                    e.Units is >= 1 and <= 10_000 && e.StaffMin is >= 1 and <= 100 && e.Amount >= 0 &&
                    !facilities.ContainsKey(e.FacilityId!));
                facilities.Add(e.FacilityId!, new(e.FacilityId!, e.Group, e.Site!, e.Service!, e.Units!.Value, e.StaffMin!.Value, e.Amount));
                break;

            case "staffFacility":
            {
                Check(mandated && !body.Dependents.Contains(who) && ModuleCatalog.ValidId(e.FacilityId) &&
                    facilities.TryGetValue(e.FacilityId!, out var f) && f.Group == e.Group &&
                    social.Member(e.Group, other) && body.Staff.Contains(other) && f.Staff.Add(other));
                break;
            }

            case "relieveFacility":
            {
                Check(mandated && !body.Dependents.Contains(who) && ModuleCatalog.ValidId(e.FacilityId) &&
                    facilities.TryGetValue(e.FacilityId!, out var f) && f.Group == e.Group && f.Staff.Remove(other));
                break;
            }

            case "enrollFacility":
            {
                Check(ModuleCatalog.ValidId(e.FacilityId) && facilities.TryGetValue(e.FacilityId!, out var f) &&
                    f.Group == e.Group && (mandated || f.Staff.Contains(who)) &&
                    social.Member(e.Group, reference) && f.Enrolled.Count < f.Capacity && f.Enrolled.Add(reference));
                break;
            }

            case "releaseFacility":
            {
                Check(ModuleCatalog.ValidId(e.FacilityId) && facilities.TryGetValue(e.FacilityId!, out var f) &&
                    f.Group == e.Group && (mandated || f.Staff.Contains(who) || who == reference) &&
                    f.Enrolled.Remove(reference));
                break;
            }

            case "serveFacility":
            {
                FacilityState? f = null;
                Check(mandated && !body.Dependents.Contains(who) && ModuleCatalog.ValidId(e.FacilityId) &&
                    facilities.TryGetValue(e.FacilityId!, out f) && f!.Group == e.Group &&
                    f.Staff.Count(a => social.Member(e.Group, a)) >= f.StaffMin &&
                    social.Member(e.Group, other) && f.Staff.Contains(other) &&
                    social.Member(e.Group, reference) && f.Enrolled.Contains(reference) &&
                    !shifts.Contains((other, e.Tick)) && e.Amount >= 0);
                behavior?.CheckContact(other, reference, e.Tick);
                behavior?.RequireAvailable(other, f!.Site);
                if (e.Amount > 0)
                {
                    if (!replay) Check(bank.Balance(body.Account).Amount - GroupReserved(e.Group) >= e.Amount);
                    bank.Settle("council", e.EventId, body.Account, other, e.Amount, replay: replay);
                }
                shifts.Add((other, e.Tick));
                f!.ServedCount++;
                f.ConsecutiveMissed = 0;
                break;
            }

            case "missFacility":
            {
                FacilityState? f = null;
                Check(ModuleCatalog.ValidId(e.FacilityId) && facilities.TryGetValue(e.FacilityId!, out f) &&
                    f!.Group == e.Group && (mandated || f.Staff.Contains(who) || who == reference) &&
                    social.Member(e.Group, reference) &&
                    (f.Staff.Count(a => social.Member(e.Group, a)) < f.StaffMin || f.Enrolled.Count >= f.Capacity));
                f!.MissedCount++;
                f.ConsecutiveMissed++;
                break;
            }

            case "zoneMarket":
                Check(mandated && !body.Dependents.Contains(who) && ModuleCatalog.ValidId(e.Site) && e.Units is >= 0 and <= 64);
                if (marketZones.TryGetValue(e.Site!, out var existingZone)) Check(existingZone.Group == e.Group);
                marketZones[e.Site!] = (e.Group, e.Units!.Value);
                break;

            case "unzoneMarket":
                Check(mandated && !body.Dependents.Contains(who) && ModuleCatalog.ValidId(e.Site) &&
                    marketZones.TryGetValue(e.Site!, out var curZone) && curZone.Group == e.Group);
                marketZones.Remove(e.Site!);
                break;
        }
    }
}
