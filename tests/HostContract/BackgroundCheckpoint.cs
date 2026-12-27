#nullable enable
using SocietySim.Hosting;

internal static class BackgroundCheckpoint
{
    public static void Check(string directory)
    {
        // Exercise the streaming size boundary without filling a 128 MiB file.
        using (var target = new MemoryStream())
        using (var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256))
        using (var limited = new CheckpointPayloadStream(target, hash, new("test", 4)))
        {
            limited.Write(new byte[] { 1, 2, 3, 4 });
            try { limited.WriteByte(5); throw new Exception("Checkpoint payload overflow was accepted."); }
            catch (InvalidDataException) { }
            if (target.Length != 4) throw new Exception("Limit check wrote excess data.");
        }
        // Check the stored side of a compressed write too, including the final encoder flush.
        using (var target = new MemoryStream())
        using (var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256))
        using (var limited = new CheckpointPayloadStream(target, hash, new("test", 128)))
        {
            var bytes = new byte[4096];
            new Random(716).NextBytes(bytes);
            try
            {
                using (var encoder = new System.IO.Compression.BrotliStream(limited,
                    System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
                    encoder.Write(bytes);
                throw new Exception("Stored compressed overflow was accepted.");
            }
            catch (InvalidDataException) { }
            if (target.Length > 128) throw new Exception("Compressed size guard wrote excess data.");
        }
        Exercise(directory, null);
        Exercise(directory, "br1");
        Console.WriteLine("PASS: one background writer, frozen capture, live reads/writes and byte-identical snapshot.");
    }

    private static void Exercise(string directory, string? encoding)
    {
        // Gate a local scheduler without changing thread-pool limits for the rest of the host.
        var pair = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, maxConcurrencyLevel: 1);
        var scheduler = pair.ExclusiveScheduler;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var manifest = new HostManifest(1, "snapshot-test", ["actorIds", "witnesses", "accountIds", "openingBalances"], ["memory", "economy"]);
        manifest = manifest with { CheckpointEncoding=encoding };
        var slot = Path.Combine(directory, "frozen"+encoding+".sim");
        using (var game = EngineSession.Connect(manifest, slot))
        {
            game.RegisterActor("witness");
            game.OpenAccount(new("shop", "coin", 0));
            game.OpenAccount(new("trainer", "coin", 4));
            var witnesses = new[] { "witness" };
            game.Observe(new("first", 1, "A bell sounded.", witnesses));
            game.Save();
            byte[] expected = File.ReadAllBytes(slot);
            string ticket;
            try
            {
                var held = Task.Factory.StartNew(() => { entered.Set(); release.Wait(); },
                    CancellationToken.None, TaskCreationOptions.None, scheduler);
                if (!entered.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Worker gate timed out.");
                ticket = game.BeginSave(scheduler);
                if (game.SaveStatus(ticket).State != "writing") throw new Exception("Premature durable receipt.");
                foreach (Action attempt in new Action[] { () => game.BeginSave(), game.Save })
                {
                    try { attempt(); }
                    catch (InvalidOperationException ex) when (ex.Message.Contains("still writing")) { continue; }
                    throw new Exception("A second writer entered the slot.");
                }
                witnesses[0] = "outsider";
                game.Observe(new("later", 2, "A second bell sounded.", ["witness"]));
                game.Transfer(new("sale", "trainer", "shop", 3));
                if (game.Recall("witness").Length != 2 || game.Balance("shop").Amount != 3)
                    throw new Exception("Live world stopped during the checkpoint.");
                game.Configure(manifest with { Enable = [] });
                release.Set();
                held.GetAwaiter().GetResult();
                if (!SpinWait.SpinUntil(() => game.SaveStatus(ticket).State != "writing", TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("Snapshot did not finish.");
                var receipt = game.SaveStatus(ticket);
                if (receipt.State != "durable" || receipt.PayloadSha256 == null || !expected.SequenceEqual(File.ReadAllBytes(slot)))
                    throw new Exception("Background snapshot diverged from its capture.");
            }
            finally
            {
                release.Set();
                pair.Complete();
                pair.Completion.GetAwaiter().GetResult();
            }
        }
        using var restored = EngineSession.Connect(manifest, slot);
        if (restored.Recall("witness").Single().EventId != "first" || restored.Balance("shop").Amount != 0)
            throw new Exception("Later transactions leaked into the old checkpoint.");
    }
}
