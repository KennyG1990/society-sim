namespace Brickward.CombinedLoad;

public static class SocialLifeChecks
{
    public static object Run()
    {
        const int count = 96;
        CitySimulation Fresh(bool history)
        {
            var city = new CitySimulation(count, 20261129, 0, true, new BenchMetrics());
            city.EnableTown(8);
            if (city.Town.Social == null) city.InitializeSocialLife();
            city.Town.Social!.UseRelationshipHistory = history;
            return city;
        }
        void Require(bool result, string message)
        {
            if (!result) throw new InvalidOperationException("Household social check: " + message);
        }

        var learned = Fresh(true);
        var neutral = Fresh(false);
        var census = Enumerable.Range(1, count).Select(id => learned.SocialResident(id)!).ToArray();
        var homes = learned.Snapshot().Residents.ToDictionary(p => p.Id, p => p.Home);
        Require(census.All(p => p.HouseholdId > 0 && p.ResidentId > 0 && (!p.HousemateId.HasValue ||
            homes[p.ResidentId] == homes[p.HousemateId.Value])), "every resident needs a real home");
        Require(census.GroupBy(p => p.HouseholdId).All(group => group.Count() is 1 or 2), "household coverage");
        Require(census[0].HousemateId == 2 && census[1].HousemateId == 1, "established care pair");
        Require(census.Select(p => p.SharingPreference).Distinct().Count() > 1, "individual preferences");

        SocialChoice? first = null;
        int until = 0;
        for (int day = 0; day < 40 && first == null; day++)
        {
            until = day * 1440 + 400;
            learned.AdvanceTo(until);
            neutral.AdvanceTo(until);
            first = learned.SocialSummary()!.FirstChanged;
            if (first == null)
            {
                Require(learned.Snapshot().Residents.SequenceEqual(neutral.Snapshot().Residents),
                    "residents diverged before any memory-conditioned choice");
                Require(learned.Town.Social!.Trust.SequenceEqual(neutral.Town.Social!.Trust),
                    "trust diverged without an observed decision");
            }
        }
        if (first is not {} choice) throw new InvalidOperationException("No history-conditioned decision in the comparison window.");
        var learnedState = learned.Town.Social!;
        var neutralState = neutral.Town.Social!;
        var original = learned.Snapshot().Residents;
        var control = neutral.Snapshot().Residents;
        string expectedGiverKind = choice.Gave ? "meal_shared" : "meal_declined";
        string controlGiverKind = choice.Gave ? "meal_declined" : "meal_shared";
        var owner = learned.Ask(choice.Giver, choice.Prior.Id);
        int outsider = Enumerable.Range(1, count).First(i => i != choice.Giver && i != choice.Requester);
        Require(learned.Ask(outsider, choice.Prior.Id).Evidence.Length == 0, "a stranger learned a private interaction");
        Require(owner.Evidence.Any(e => e.ResidentId == choice.Giver && e.Id == choice.Prior.Id),
            "giver cannot retrieve their own causal episode");
        Require(learnedState.LastEncounter[choice.Giver-1]?.Kind == expectedGiverKind &&
                neutralState.LastEncounter[choice.Giver-1]?.Kind == controlGiverKind,
            "paired worlds must actually hand over opposite quantities");
        int relief = choice.Gave ? control[choice.Requester-1].Hunger - original[choice.Requester-1].Hunger :
            original[choice.Requester-1].Hunger - control[choice.Requester-1].Hunger;
        Require(relief == 27, "the changed decision must feed the real requester");
        Require(neutralState.HistoryChangedChoices == 0 && learnedState.HistoryChangedChoices > 0,
            "history-off arm must ignore learned ties");
        learned.VerifyTown();
        neutral.VerifyTown();

        string directory = Path.Combine(Path.GetTempPath(), $"society-sim-social-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "world.town");
            TownSave.Write(learned, path);
            var restored = TownSave.Read(path);
            Require(TownSave.Digest(restored) == TownSave.Digest(learned), "checkpoint changed prior or decisions");
            learned.AdvanceTo(until+1440);
            restored.AdvanceTo(until+1440);
            Require(TownSave.Digest(restored) == TownSave.Digest(learned), "reloaded meals settled differently");
            // Simulate a corrupt typed field after its checksum has already been accepted.
            restored.Town.Social!.Packed++;
            bool rejected = false;
            try { restored.VerifyTown(); }
            catch (InvalidDataException) { rejected = true; }
            Require(rejected, "invented portions must fail conservation");
        }
        finally { File.Delete(Path.Combine(directory, "world.town")); Directory.Delete(directory); }
        return new { passed = true, comparison = choice, observedRelief = relief,
            sampledPeople = count, final = learned.SocialSummary(), outsiderKnowsEvent = false };
    }
}
