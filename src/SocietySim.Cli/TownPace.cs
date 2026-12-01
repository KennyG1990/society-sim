using System.Diagnostics;
using Brickward.CombinedLoad;

namespace SocietySim.Cli;

public static partial class TownCommands
{
    private sealed record PaceSample(double WallSeconds, int TargetMinute, int CompletedMinute, int BehindMinutes);

    private static object Pace(Dictionary<string, string> options, Stopwatch startup, Process process)
    {
        int seconds = Number(options, "seconds", 180, 1, 3600);
        int speed = Number(options, "speed", 1000, 1, 10000);
        int target = (int)((long)seconds * speed / 60);
        bool incomeEnabled = Number(options, "income", 1, 0, 1) == 1;
        bool pickupEnabled = Number(options, "pickup", 1, 0, 1) == 1;
        string policy = options.GetValueOrDefault("policy", "balanced");
        var city = Open(options, out _);
        city.EnableCitywide(policy);
        if (incomeEnabled) city.EnableEmployerServices();
        if (pickupEnabled) city.EnableFoodPickup();
        var observations = new List<object> { city.CitywideObservation() };
        var completed = new List<long>(target);
        long stepFrequency = 60L * Stopwatch.Frequency;
        long frequency = Stopwatch.Frequency;
        long computeTicks = 0, calendarEvents = 0, longestSlice = 0;
        int longestSliceMinute = 0, partialAtCutoff = 0;
        long sliceBudget = Math.Max(1, frequency / 250); // Yield roughly every 4 ms, or before 512 events.
        long Due(int minute) => (minute * stepFrequency + speed - 1) / speed;
        // The town owner works at most one simulated minute ahead in its own allotted slot.
        // The externally observable clock advances only when the minute is both due and complete.
        var cpuStart = process.TotalProcessorTime;
        startup.Stop();
        long start = Stopwatch.GetTimestamp(), cutoff = start + seconds * frequency;
        int minute = 1;
        while (minute <= target)
        {
            WaitUntil(start + Due(minute - 1));
            if (Stopwatch.GetTimestamp() >= cutoff) break;
            bool done = false;
            int eventsThisMinute = 0;
            do
            {
                long before = Stopwatch.GetTimestamp();
                if (before >= cutoff) break;
                done = city.AdvanceEvents(minute, 512, Math.Min(cutoff, before + sliceBudget), out int ran);
                long after = Stopwatch.GetTimestamp();
                long duration = after - before;
                computeTicks += duration;
                if (duration > longestSlice) { longestSlice = duration; longestSliceMinute = minute; }
                eventsThisMinute += ran;
                calendarEvents += ran;
                if (done)
                {
                    completed.Add(after - start);
                    if (minute % 1440 == 0 && minute < target && after < cutoff)
                        observations.Add(city.CitywideObservation());
                }
            } while (!done);
            if (!done)
            {
                // A partially applied minute must finish before invariants or census can read it.
                if (eventsThisMinute > 0) partialAtCutoff = minute;
                break;
            }
            minute++;
        }
        WaitUntil(cutoff);
        long wallStopped = Stopwatch.GetTimestamp();
        var windowCpu = process.TotalProcessorTime - cpuStart;
        int countAtDeadline = completed.Count(t => t <= cutoff - start);
        int missed = target - countAtDeadline;
        double worstLate = Math.Max(0, seconds * 1000.0 - Due(countAtDeadline + 1) * 1000.0 / frequency);
        int aboveOneMinute = 0;
        for (int i = 0; i < countAtDeadline; i++)
        {
            long late = completed[i] - Due(i + 1);
            if (late > 0) missed++;
            if (late > (double)stepFrequency / speed) aboveOneMinute++;
            worstLate = Math.Max(worstLate, late * 1000.0 / frequency);
        }
        var checkpoints = new List<PaceSample>();
        int ready = 0;
        void SampleWindow(int atSecond)
        {
            int expected = (int)((long)atSecond * speed / 60);
            while (ready < expected && ready < completed.Count && completed[ready] <= (long)atSecond * frequency) ready++;
            checkpoints.Add(new(atSecond, expected, ready, expected - ready));
        }
        for (int at = 10; at < seconds; at += 10) SampleWindow(at);
        SampleWindow(seconds);

        long settleStart = Stopwatch.GetTimestamp();
        int settlingEvents = 0;
        if (partialAtCutoff != 0)
        {
            bool done;
            do
            {
                done = city.AdvanceEvents(partialAtCutoff, 512, long.MaxValue, out int ran);
                settlingEvents += ran;
            } while (!done);
        }
        double settleMs = Stopwatch.GetElapsedTime(settleStart).TotalMilliseconds;
        var verify = Stopwatch.StartNew();
        city.VerifyTown();
        var census = city.CityCensus();
        if (!census.Reconciled || census.Population != city.TownPopulation ||
            census.HomeTotal != city.TownPopulation || census.PresentTotal != city.TownPopulation)
            throw new InvalidOperationException("The completed resident census did not reconcile.");
        var town = city.TownSummary();
        var income = city.EmployerServiceReport();
        var pickup = city.FoodPickupReport();
        var civic = city.CivicReport();
        var supply = city.SupplyReport();
        var culture = city.CultureReport();
        var social = city.SocialSummary();
        if (city.TownTick > 0) observations.Add(city.CitywideObservation());
        verify.Stop();
        process.Refresh();
        return new {
            population = city.TownPopulation, targetMultiplier = speed, windowSeconds = seconds,
            targetMinutes = target, completedAtDeadline = countAtDeadline,
            achievedMultiplier = countAtDeadline * 60.0 / seconds,
            actualWallMs = (wallStopped - start) * 1000.0 / frequency,
            measuredWallMultiplier = countAtDeadline * 60.0 * frequency / (wallStopped - start),
            metWindowTarget = countAtDeadline == target, missedMinuteDeadlines = missed,
            completedOverOneMinuteLate = aboveOneMinute, worstDeadlineLatenessMs = worstLate,
            computeMs = computeTicks * 1000.0 / frequency, windowCpuMs = windowCpu.TotalMilliseconds,
            longestSliceMs = longestSlice * 1000.0 / frequency, longestSliceMinute,
            calendarEventsBeforeStop = calendarEvents, samples = checkpoints,
            postDeadlineMinutes = city.TownTick - countAtDeadline, postDeadlineSettlementMs = settleMs,
            postDeadlineSettlementEvents = settlingEvents, reportedWorldMinute = city.TownTick,
            startupMs = startup.Elapsed.TotalMilliseconds, verificationAndReportsMs = verify.Elapsed.TotalMilliseconds,
            peakWorkingSetBytes = process.PeakWorkingSet64, affinityCpuCount = Affinity(process),
            priorityClass = process.PriorityClass.ToString(), detailedNow = city.Town.ActiveIds.Length,
            seenInDetail = city.Town.VisitsByResident.Count(v => v != 0) + (city.Town.Social?.History?.Families?.Children.Count(c => c.DetailVisits > 0) ?? 0),
            incomeEnabled, pickupEnabled, policy, town, income, pickup, civic, supply, culture, social, census, observations,
            offscreenEvents = city.Town.OffscreenEvents
        };
    }

    private static void WaitUntil(long deadline)
    {
        while (true)
        {
            long remaining = deadline - Stopwatch.GetTimestamp();
            if (remaining <= 0) return;
            // Sleep between deadlines; reserve no second thread and avoid a busy wait.
            int ms = (int)Math.Clamp(remaining * 1000.0 / Stopwatch.Frequency, 1, 100);
            Thread.Sleep(ms);
        }
    }
}
