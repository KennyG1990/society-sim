namespace Brickward.CombinedLoad;

internal static class TownCultureChecks
{
    public static object Run()
    {
        var city = new CitySimulation(192, 20261129, 0, true, new BenchMetrics());
        city.EnableTown(8);
        city.EnableCulture();
        int seeded = city.Town.Culture!.Practice.Count(p => p > 0);
        PlazaLesson? lesson = null;
        bool observed = false;
        for (int day = 0; day < 7 && !observed; day++)
        {
            for (int minute = 1080; minute <= 1300 && !observed; minute++)
            {
                city.AdvanceTo(day * 1440 + minute);
                lesson = city.Town.Culture.FirstLesson;
                if (lesson == null) continue;
                var c = city.Town.Culture;
                int d = CitySimulation.DistrictOfTile(lesson.PlazaNode);
                observed = c.Present[d].Contains(lesson.TeacherId) && c.Present[d].Contains(lesson.LearnerId)
                    && c.Learnt[lesson.LearnerId-1] is { } e && e.Id == lesson.ReceiptId && e.Tick == lesson.Tick;
            }
        }
        if (!observed || lesson == null) throw new InvalidOperationException("No witnessed, co-present lesson.");
        var district = CitySimulation.DistrictOfTile(lesson.PlazaNode);
        var stranger = Enumerable.Range(1,192).First(id => !city.Town.Culture.Present[district].Contains(id));
        if (city.Ask(stranger, lesson.ReceiptId).Evidence.Length != 0)
            throw new InvalidOperationException("A stranger knew a private receipt.");

        string temp = Path.Combine(Path.GetTempPath(), "society-sim-plaza-" + Guid.NewGuid().ToString("N") + ".town");
        try
        {
            TownSave.Write(city, temp);
            var twin = TownSave.Read(temp);
            const int till = 14 * 1440;
            city.AdvanceTo(till);
            twin.AdvanceTo(till);
            city.VerifyCulture();
            if (TownSave.Digest(city) != TownSave.Digest(twin)) throw new InvalidOperationException("Plaza resume diverged.");
            var c = city.Town.Culture;
            var choice = c.FirstChangedBooking ?? throw new InvalidOperationException("Learning did not affect any later booking.");
            var source = c.Learnt[choice.ResidentId-1] ?? throw new InvalidOperationException("Missing own source.");
            int relayed = c.Teacher.Count(id => id > 0 && c.Learnt[id-1].HasValue);
            if (source.Tick / 1440 >= choice.Tick / 1440 || source.Id != choice.LessonReceiptId ||
                !(choice.BaseThreshold <= choice.Draw && choice.Draw < choice.LearnedThreshold) ||
                c.Lessons.Sum() != c.Practice.Count(p => p > 0) - seeded || relayed == 0 ||
                c.AtCapacity == 0 || c.PrioritizedNeeds == 0 || c.Present.Any(people => people.Count != 0))
                throw new InvalidOperationException("Cultural learning, opening times, capacity or competing needs failed.");
            // Adopt in the middle of an existing town's workday. Personal and financial history
            // must remain intact, and later leisure must begin at an actual return home.
            var original = new CitySimulation(96, 20261129, 0, true, new BenchMetrics());
            original.EnableTown(4);
            original.AdvanceTo(1910);
            TownSave.Write(original, temp);
            var adopted = TownSave.Read(temp);
            var before = adopted.Snapshot();
            adopted.EnableCulture();
            adopted.EnableCulture();
            if (adopted.TownTick != 1910 || !adopted.Snapshot().Residents.SequenceEqual(before.Residents) ||
                adopted.Town.Culture!.Visits.Sum() != 0 || adopted.Town.Culture.Lessons.Sum() != 0)
                throw new InvalidOperationException("Adopting plaza life altered an earlier workday.");
            adopted.AdvanceTo(5 * 1440);
            adopted.VerifyCulture();
            if (adopted.Town.Culture.Visits.Sum() == 0 || adopted.Town.Culture.FirstLesson is not { Tick: >= 1910 })
                throw new InvalidOperationException("Adopted town did not hold its own subsequent gatherings.");
            return new { passed = true, seed = 20261129, population = 192, seeded, lesson, choice, stranger, adoptedAt = 1910,
                visits = c.Visits.Sum(), learned = c.Lessons.Sum(), lessonsTaughtByLearners = relayed,
                c.AtCapacity, c.PrioritizedNeeds, c.MemoryChangedBookings };
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
