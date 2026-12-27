#nullable enable
using SocietySim.Hosting;

// What needs goods or coins from somebody and takes several steps: caravans, things that a few people build together, and markets.
internal sealed partial class StoryWriter
{
    private readonly List<(string Id, string From, string To)> routes = [];
    private readonly HashSet<string> towns = new(StringComparer.Ordinal);

    // A lot that somebody holds and hasn't offered.
    private Lot? Spare(StoryGame game, Func<Lot, bool>? fits = null)
    {
        if (Peek(() => game.Session.ReadTrade()) is not { } book) return null;
        var spare = book.Lots.Where(l => l.Owner == l.Holder && book.Offers.All(o => o.LotId != l.Id) && fits?.Invoke(l) != false).OrderBy(l => l.Id, StringComparer.Ordinal).ToArray();
        return spare.Length == 0 ? null : One(spare);
    }

    private Step? Caravans(StoryGame game)
    {
        if (places.FirstOrDefault(p => !towns.Contains(p)) is { } town)
        {
            towns.Add(town);
            return At("defineSettlement", new SettlementDefRequest(Name("event"), 0, town, One(["settlement", "outpost"]), TariffAccount: Often(50) ? One(people) : null));
        }
        if (routes.Count == 0 || Often(8))
        {
            string start = One(places), end = One([.. places.Where(p => p != start)]);
            routes.Add((Name("route"), start, end));
            return At("defineRoute", new NetworkRouteRequest(Name("event"), 0, routes[^1].Id, start, end, dice.Next(1, 5), dice.Next(1, 8), TariffBps: Often(50) ? dice.Next(0, 3_000) : 0));
        }
        var caravans = Peek(() => game.Session.NetworkStatus(new()))?.Caravans.Where(c => c.CompletedTick == null).ToArray() ?? [];
        if (caravans.Length == 0 || Often(30))
        {
            var (id, from, to) = One(routes);
            if (Often(50)) (from, to) = (to, from);
            string leader = One(people);
            int coins = Often(60) ? dice.Next(1, 60) : 0;
            var load = Spare(game, l => l.Site == from);
            return At("dispatchCaravan", new CaravanDispatchRequest(Name("event"), 0, Name("caravan"), id, from, to, leader,
                Cargo: load != null && Often(90) ? [new(load.Id, load.Good, Some(load.Units), load.Owner)] : null, CoinEscrow: coins, CoinAccount: coins > 0 ? One(people) : null,
                SponsorId: Often(40) ? One(people) : null));
        }
        var caravan = One(caravans);
        if (Often(50)) return At("arriveCaravan", new CaravanArriveRequest(Name("event"), 0, caravan.CaravanId, Often(50) ? One(people) : null));
        string what = One(["delay", "loss", "loss", "loss", "abort", "reroute"]);
        long lost = what == "loss" && Often(50) ? dice.NextInt64(0, caravan.RemainingCoinEscrow + 1) : 0;
        return At("reportCaravanEvent", new CaravanEventRequest(Name("event"), 0, caravan.CaravanId, what, what == "delay" ? dice.Next(1, 6) : 0,
            NewRouteId: what == "reroute" ? One(routes).Id : null, CargoLosses: what == "loss" && caravan.Cargo.Length > 0 && Often(80) ? [new(caravan.Cargo[0].OriginalLotId, Some(caravan.Cargo[0].RemainingUnits, 1))] : null, CoinLost: lost, CoinLossAccount: lost > 0 ? One(people) : null));
    }

    private Step? Crews(StoryGame game)
    {
        var projects = Peek(() => game.Session.CrewProjectStatus(new()))?.Projects.Where(p => p.CompletedTick == null).ToArray() ?? [];
        if (projects.Length == 0 || Often(10))
            return At("createCrewProject", new CrewProjectRequest(Name("event"), 0, Name("project"), One(people), "A bridge",
                [.. Enumerable.Range(0, dice.Next(1, 3)).Select(_ => new CrewStageSpec(Name("stage"), One(["building", "baking"]), Often(80) ? 0 : dice.Next(1, 20), One(places), Often(80) ? [new(One(goods), dice.Next(1, 8))] : null))]));
        var project = One(projects);
        var stage = One(project.Stages);
        switch (dice.Next(6))
        {
            case 0: return At("assignCrewMember", new CrewAssignRequest(Name("event"), 0, project.ProjectId, stage.StageId, One(people), project.CoordinatorId));
            case 1 or 2 when stage.Materials.Length > 0 && One(stage.Materials) is var needed && Spare(game, l => l.Good == needed.Good && l.Site == stage.Site) is { } gift:
                return At("commitCrewPool", new CrewPoolCommitRequest(Name("event"), 0, project.ProjectId, stage.StageId, gift.Owner, gift.Id, gift.Good, Some(Math.Min(gift.Units, needed.RequiredUnits)), stage.Site));
            case 3: return At("completeCrewStage", new CrewStageCompleteRequest(Name("event"), 0, project.ProjectId, stage.StageId, stage.AssignedActor ?? One(people)));
            case 4: return At("manageCrewProject", new CrewProjectManageRequest(Name("event"), 0, project.ProjectId, One(["absence", "refund", "refund", "cancel"]), stage.StageId, One(people),
                project.Commits.Length > 0 ? One(project.Commits).CommitId : null));
            // What's missing turns up where it's needed.
            default: return stage.Materials.Length == 0 ? null : At("trade", new Trade(Name("trade"), "stock", One(people), 0, Site: stage.Site, Good: One(stage.Materials).Good, Units: dice.Next(1, 12)));
        }
    }

    private Step? Markets(StoryGame game)
    {
        if (Often(15)) return At("configureMarket", new MarketConfigRequest(Name("event"), 0, One(places), One(goods), 5, 1, dice.Next(6, 40)));
        if (Spare(game) is not { } lot) return null;
        return At("marketTrade", new MarketTradeRequest(Name("event"), 0, One([.. people.Where(p => p != lot.Owner)]), lot.Owner, lot.Site, lot.Good, lot.Id, Some(lot.Units), dice.Next(1, 12), Often(30)));
    }
}
