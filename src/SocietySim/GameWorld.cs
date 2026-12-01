using Brickward.CombinedLoad;

namespace SocietySim;

/// <summary>A single host owns advancement, decisions and saving. Other threads may read LatestFrame.</summary>
public sealed class GameWorld
{
    private readonly CitySimulation city;
    private readonly TownSession session;

    private GameWorld(CitySimulation city, IReadOnlyList<int>? trackedResidents)
    {
        this.city = city;
        session = new TownSession(city, trackedResidents);
    }

    /// <summary>Start the basic work, shopping and care profile. Other profiles can be founded with the CLI and opened here.</summary>
    public static GameWorld FoundTown(int population, int seed, IReadOnlyList<int>? trackedResidents = null)
    {
        if (population is < 1 or > 100_000)
            throw new ArgumentOutOfRangeException(nameof(population));

        var city = new CitySimulation(population, seed, 0, true, new BenchMetrics());
        city.EnableTown(Math.Min(16, population));
        return new GameWorld(city, trackedResidents);
    }

    public static GameWorld Open(string path, IReadOnlyList<int>? trackedResidents = null) =>
        new(TownSave.Read(path), trackedResidents);

    public TownFrame LatestFrame => session.LatestFrame;

    public SliceResult AdvanceSlice(int targetMinute, int maxEvents = 32, double maxMilliseconds = 2) =>
        session.AdvanceSlice(targetMinute, maxEvents, maxMilliseconds);

    public ResidentAnswer Ask(int residentId)
    {
        RequireSettled();
        return city.Ask(residentId);
    }

    public CareOffer[] CareOffers()
    {
        RequireSettled();
        return city.CareOffers();
    }

    public void CoverCare(int caregiverId)
    {
        RequireSettled();
        city.CoverCare(caregiverId);
    }

    public void Save(string path)
    {
        RequireSettled();
        TownSave.Write(city, path);
    }

    private void RequireSettled()
    {
        if (session.IsAdvancing)
            throw new InvalidOperationException("Complete the pending simulation slice first.");
    }
}
