using System.Collections.Concurrent;
using System.Diagnostics;

namespace Brickward.CombinedLoad;

public readonly record struct ResidentState(int Id, int Home, int Work, int Place, long Cash, int Hunger, int Fatigue, long LastEventId);
public readonly record struct CityEvent(long Id, int Tick, int ResidentId, string Kind, string Summary);
public sealed record CitySnapshot(int Tick, ResidentState[] Residents, long EmployerCash, long ShopCash, long ShopStock, CityCounters Counters);
public sealed record CityCounters(long CommutesStarted, long CommutesCompleted, long ShiftsPaid, long WagesCents,
    long Purchases, long PurchaseCents, long StockUnitsSold, long MissedPurchases, long RouteSearches,
    long RouteCacheHits, long RoadClosures);

public sealed record PhaseTiming(string Phase, int Samples, long Units, double TotalMs, double P50Ms, double P95Ms, double P99Ms, double MaxMs);

public sealed class BenchMetrics
{
    private readonly ConcurrentDictionary<string, Series> series = new();
    internal bool Enabled { get; set; } = true;

    public void Record(string phase, long startTimestamp, long units = 1) =>
        Add(phase, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, units);

    public void Add(string phase, double milliseconds, long units = 1)
    {
        if (!Enabled) return;
        Series data = series.GetOrAdd(phase, static _ => new Series());
        lock (data)
        {
            data.Times.Add(milliseconds);
            data.Units += units;
        }
    }

    public PhaseTiming[] Read()
    {
        return series.Select(item =>
        {
            lock (item.Value)
            {
                double[] values = item.Value.Times.ToArray();
                Array.Sort(values);
                return new PhaseTiming(item.Key, values.Length, item.Value.Units, values.Sum(),
                    Percentile(values, 0.50), Percentile(values, 0.95), Percentile(values, 0.99), values[^1]);
            }
        }).OrderByDescending(timing => timing.TotalMs).ToArray();
    }

    private static double Percentile(double[] array, double percentile) =>
        array[Math.Max(0, (int)Math.Ceiling(array.Length * percentile) - 1)];

    private sealed class Series
    {
        public readonly List<double> Times = new();
        public long Units;
    }
}
