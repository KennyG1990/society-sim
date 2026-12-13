using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using SocietySim.Hosting;

namespace SocietySim.Cli;

internal static class OperatorServer
{
    internal const string DefaultPipe = "society-sim";
    private static readonly UTF8Encoding Utf8 = new(false);

    internal static int Run(string[] args)
    {
        Console.OutputEncoding = Utf8;
        if (args[0] == "attach")
        {
            if (args.Length > 2) throw new ArgumentException("Usage: attach [NAME]");
            return Attach(CheckName(args.Length == 2 ? args[1] : DefaultPipe));
        }
        string? manifestPath = null, slot = null;
        string name = DefaultPipe;
        bool json = false;
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--manifest" when i + 1 < args.Length: manifestPath = args[++i]; break;
                case "--slot" when i + 1 < args.Length: slot = args[++i]; break;
                case "--pipe" when i + 1 < args.Length: name = CheckName(args[++i]); break;
                case "--json": json = true; break;
                default: throw new ArgumentException("Usage: serve [--manifest FILE] [--slot FILE] [--pipe NAME] [--json]");
            }
        }
        HostManifest manifest = manifestPath == null ? new(1, "operator-world", [], [])
            : JsonSerializer.Deserialize<HostManifest>(File.ReadAllText(manifestPath), EngineSession.Json)
                ?? throw new ArgumentException("Missing manifest.");
        slot = Path.GetFullPath(slot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SocietySim", "Operator", name + ".sim"));
        Directory.CreateDirectory(Path.GetDirectoryName(slot)!);
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
        using var session = EngineSession.Connect(manifest, slot);
        using var stop = new CancellationTokenSource();
        var monitor = new OperatorMonitor(session, name, json);
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            // Keep every command and every checkpoint on this owner thread. The monitor only reads counters.
            var display = Task.Run(() => monitor.Display(stop));
            if (Console.IsInputRedirected)
                _ = Task.Run(() => { while (Console.ReadLine() is string input) if (input.Trim() == "quit") { stop.Cancel(); break; } });
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    pipe.WaitForConnectionAsync(stop.Token).GetAwaiter().GetResult();
                    monitor.Connected = true;
                    try { ServeClient(pipe, session, monitor, stop.Token); }
                    // The peer can close while quit cancels the pending read or flush. File and
                    // checkpoint failures are handled separately, outside this transport boundary.
                    catch (IOException) { /* Disconnected adapter, including during shutdown. */ }
                    finally
                    {
                        monitor.Connected = false;
                        session.DisconnectAdapter();
                        // A peer EOF may set IsConnected=false while the server handle is still
                        // in the Broken state. Reset every accepted connection before waiting again.
                        pipe.Disconnect();
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally
            {
                stop.Cancel();
                try { display.GetAwaiter().GetResult(); }
                finally { session.SaveOnShutdown(); }
            }
            if (!json) Console.WriteLine("Stopped. Checkpoint saved to " + slot);
            return 0;
        }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static void ServeClient(NamedPipeServerStream pipe, EngineSession session, OperatorMonitor monitor, CancellationToken stop)
    {
        using var reader = new StreamReader(pipe, Utf8, false, 4096, leaveOpen: true);
        using var writer = new StreamWriter(pipe, Utf8, 4096, leaveOpen: true) { AutoFlush = true };
        var state = session.ReadStats();
        writer.WriteLine(JsonSerializer.Serialize(new { ready = true, version = 1, state.World, state.Enabled }, EngineSession.Json));
        while (!stop.IsCancellationRequested && reader.ReadLineAsync(stop).AsTask().GetAwaiter().GetResult() is string line)
        {
            var reply = monitor.Dispatch(line);
            writer.WriteLineAsync(reply.AsMemory(), stop).GetAwaiter().GetResult();
        }
    }

    private static int Attach(string name)
    {
        Console.InputEncoding = Utf8;
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
        try { client.Connect(2000); }
        catch (TimeoutException) { throw new IOException("Server unavailable or another adapter is connected: " + name); }
        using var reader = new StreamReader(client, Utf8, false, 4096, true);
        using var writer = new StreamWriter(client, Utf8, 4096, true) { AutoFlush = true };
        Console.WriteLine(reader.ReadLine() ?? throw new EndOfStreamException("Server closed before readiness."));
        while (Console.ReadLine() is string request)
        {
            writer.WriteLine(request);
            Console.WriteLine(reader.ReadLine() ?? throw new EndOfStreamException("Server closed before replying."));
        }
        return 0;
    }

    private static string CheckName(string name)
    {
        if (name.Length is < 1 or > 48 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new ArgumentException("Use 1–48 letters, digits, hyphens or underscores for the local pipe.");
        return name;
    }
}
