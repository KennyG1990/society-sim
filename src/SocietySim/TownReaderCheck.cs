namespace Brickward.CombinedLoad;

/// <summary>Exercises the public renderer read path while the simulation owner is paused mid-update.</summary>
internal static class TownReaderCheck
{
    public static object Run(bool district = false, bool world = false)
    {
        var city = new CitySimulation(96, 20261129, 0, true, new BenchMetrics());
        city.EnableTown(8);
        if (district)
        {
            city.EnableCitywide();
            city.EnableFoodPickup();
            city.EnableEmployerServices();
            city.EnableDistrict();
            if (world) city.EnableWorldDevelopment(defaultDispatch: true);
        }
        var session = new TownSession(city, new[] {1, 2, 96});
        var original = session.LatestFrame;
        using var midUpdate = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var worker = Task.Factory.StartNew(() =>
        {
            var first = session.AdvanceSlice(1200, 1, 2);
            if (first.Complete) throw new InvalidOperationException("The fixture requires a partial update.");
            midUpdate.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Renderer did not return.");
            while (!session.AdvanceSlice(1200, 32, 2).Complete) { }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        bool readable;
        try
        {
            if (!midUpdate.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Simulation failed to yield.");
            var observed = session.LatestFrame;
            readable = ReferenceEquals(observed, original) && observed.Tick == 0 &&
                       observed.Residents.Select(p => p.ResidentId).SequenceEqual(new[] { 1, 2, 96 });
        }
        finally { release.Set(); }
        worker.GetAwaiter().GetResult();
        if (!readable || session.LatestFrame.Tick != 1200 || original.Tick != 0)
            throw new InvalidOperationException("Concurrent read exposed an incomplete update.");
        return new { readableDuringPause = true, previousTick = original.Tick,
            completedTick = session.LatestFrame.Tick, simulationWorkers = 1 };
    }
}
