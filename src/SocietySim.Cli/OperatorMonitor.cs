using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using SocietySim.Hosting;

namespace SocietySim.Cli;

internal sealed class OperatorMonitor(EngineSession session, string pipeName, bool json)
{
    private readonly object gate = new();
    private SessionStats lastStats = session.ReadStats();
    private long requests, rejected, activeSince;
    private bool lastRejected;
    internal volatile bool Connected;

    internal string Dispatch(string line)
    {
        lock (gate)
        {
            Volatile.Write(ref activeSince, Stopwatch.GetTimestamp());
            try
            {
                var reply = ModuleCommands.Reply(session, line);
                Volatile.Write(ref lastRejected, !reply.Accepted);
                Interlocked.Increment(ref requests);
                if (!reply.Accepted) Interlocked.Increment(ref rejected);
                return reply.Text;
            }
            finally { Volatile.Write(ref activeSince, 0); }
        }
    }

    private sealed record Sample(int Pid, string Pipe, string Health, bool Connected, double UptimeSeconds,
        int LogicalProcessors, double? CpuPercent, long WorkingSetBytes, long PeakWorkingSetBytes,
        long Requests, long Rejected, double? RequestsPerSecond, double? BusySeconds, SessionStats Simulation);

    internal void Display(CancellationTokenSource stop)
    {
        using var process = Process.GetCurrentProcess();
        bool terminal = !json && !Console.IsOutputRedirected;
        long start = Stopwatch.GetTimestamp(), previousTime = start, previousCount = 0;
        var previousCpu = process.TotalProcessorTime;
        bool first = true;
        try
        {
            if (terminal)
            {
                try { Console.Clear(); Console.CursorVisible = false; }
                catch (IOException) { terminal = false; }
            }
            do
            {
                long now = Stopwatch.GetTimestamp();
                process.Refresh();
                var cpu = process.TotalProcessorTime;
                double elapsed = Stopwatch.GetElapsedTime(previousTime, now).TotalSeconds;
                // Never hold up the screen while a game request is processing or saving.
                if (Monitor.TryEnter(gate))
                {
                    try { lastStats = session.ReadStats(); }
                    finally { Monitor.Exit(gate); }
                }
                long count = Interlocked.Read(ref requests);
                long since = Volatile.Read(ref activeSince);
                bool connected = Connected;
                string health = since != 0 ? "Processing" : !connected ? "Waiting for adapter" :
                    Volatile.Read(ref lastRejected) ? "Last request rejected" : "Serving";
                var sample = new Sample(process.Id, pipeName, health, connected, Stopwatch.GetElapsedTime(start, now).TotalSeconds,
                    Environment.ProcessorCount, first ? null : Math.Max(0, 100 * (cpu - previousCpu).TotalSeconds / elapsed / Environment.ProcessorCount),
                    process.WorkingSet64, process.PeakWorkingSet64, count, Interlocked.Read(ref rejected),
                    first ? null : (count - previousCount) / elapsed,
                    since == 0 ? null : Stopwatch.GetElapsedTime(since).TotalSeconds, lastStats);
                if (json) Console.WriteLine(JsonSerializer.Serialize(sample, EngineSession.Json));
                else
                {
                    try { Render(sample, terminal); }
                    catch (ArgumentOutOfRangeException) when (terminal) { /* A resize raced this frame. */ }
                }
                first = false;
                previousTime = now;
                previousCpu = cpu;
                previousCount = count;
                if (!Console.IsInputRedirected && Console.KeyAvailable && Console.ReadKey(true).Key == ConsoleKey.Q) stop.Cancel();
            } while (!stop.Token.WaitHandle.WaitOne(1000));
        }
        finally
        {
            stop.Cancel();
            if (terminal) { Console.ResetColor(); Console.CursorVisible = true; Console.WriteLine(); }
        }
    }

    private static string Bar(double fraction)
    {
        const int width = 18;
        int filled = Math.Clamp((int)Math.Round(fraction * width), 0, width);
        return "[" + new string('#', filled) + new string('-', width - filled) + "]";
    }

    private static string Number(int? n) => n?.ToString("N0", CultureInfo.InvariantCulture) ?? "-";
    private static string Format(double? n) => n?.ToString("0.0", CultureInfo.InvariantCulture) ?? "sampling";
    private static string Printable(string s) => new(s.Select(c => char.IsControl(c) ? '?' : c).ToArray());

    private static void Render(Sample s, bool terminal)
    {
        var world = s.Simulation;
        double ram = s.WorkingSetBytes / 1048576d;
        double peak = Math.Max(ram, s.PeakWorkingSetBytes / 1048576d);
        double scale = Math.Pow(2, Math.Ceiling(Math.Log2(Math.Max(64, peak))));
        var lines = new[]
        {
            "SOCIETY SIM  /  SERVER CONSOLE",
            $"{s.Health}    PID {s.Pid}    Uptime {TimeSpan.FromSeconds(s.UptimeSeconds):g}",
            $"World  {Printable(world.World)}",
            $"Local pipe  {s.Pipe}    Adapter  {(s.Connected ? "connected" : "disconnected")}",
            "",
            $"CPU  {Bar((s.CpuPercent ?? 0) / 100)}  {(s.CpuPercent.HasValue ? Format(s.CpuPercent) + "%" : "sampling")} of {s.LogicalProcessors} logical CPUs",
            $"RAM  {Bar(ram / scale)}  {ram:0.0} MiB resident   (scale {scale:0} MiB)",
            $"Load  {Format(s.RequestsPerSecond)} req/s    {s.Requests} handled    {s.Rejected} rejected",
            s.BusySeconds is double busy ? $"Current request  {busy:0.0}s    Counters show last available state" : $"Peak RAM  {peak:0.0} MiB",
            "",
            "SIMULATION",
            "Enabled  " + (world.Enabled.Length == 0 ? "none" : string.Join(", ", world.Enabled)),
            $"Bound identities  {Number(world.BoundIdentities)}    Memory actors  {Number(world.MemoryActors)}    Observations  {Number(world.Observations)}",
            $"Workers  {Number(world.Workers)}    Meal schedules  {Number(world.MealSchedules)}    Workday tick  {world.WorkdayTick?.ToString() ?? "-"}",
            $"Accounts  {Number(world.Accounts)}    Civic units  {Number(world.CivicUnits)}",
            "",
            "Q / Ctrl+C  Save and stop     -  inactive or unconfigured"
        };
        if (!terminal) { Console.WriteLine(string.Join(Environment.NewLine, lines)); return; }
        int width = Math.Max(1, Console.WindowWidth - 1);
        int height = Math.Min(lines.Length, Console.WindowHeight - 1);
        for (int i = 0; i < height; i++)
        {
            Console.SetCursorPosition(0, i);
            Console.ForegroundColor = i is 0 or 10 ? ConsoleColor.Cyan : i == 1 && s.Health == "Last request rejected" ? ConsoleColor.Yellow : ConsoleColor.Gray;
            Console.Write(lines[i][..Math.Min(width, lines[i].Length)].PadRight(width));
        }
    }
}
