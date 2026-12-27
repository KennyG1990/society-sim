#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Full lists of borrowed item events and items drop what nobody needs instead of refusing for good (#332).</summary>
internal static class BorrowedAssetLimitsContract
{
    private const int MaxItems = 4_096, MaxEvents = 32_768, PerCleanup = 1_024;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static string Show(EngineSession game) => JsonSerializer.Serialize(game.AssetStatus());

    private static void Refused(EngineSession game, Action act, string expected, string message)
    {
        string before = Show(game);
        try { act(); }
        catch (Exception ex) when (ex.Message.Contains(expected, StringComparison.Ordinal))
        {
            Require(Show(game) == before, message + " The refused call changed the items.");
            return;
        }
        catch (Exception ex) { throw new Exception($"{message} Got: {ex.Message}"); }
        throw new Exception($"{message} It was accepted.");
    }

    private static HostManifest Manifest(string? encoding = null) =>
        new(1, "loans", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };

    private static EngineSession Start(string slot, string? encoding = null, int workers = 0)
    {
        var game = EngineSession.Connect(Manifest(encoding), slot);
        game.SetupAutonomy(new([new("depot", [], [])], Execution: "host", Retention: 100));
        game.DefineNeed(new("energy", 100, 0));
        game.BindActor(new("hub", "hub", "institution"));
        foreach (string id in new[] { "lead", "tech", "mate", "mule" }.Concat(Enumerable.Range(0, workers).Select(i => $"w{i:D3}")))
        {
            game.BindActor(new(id, id, "worker"));
            game.AddNeed(new(id, "energy", 95));
            game.EnrollActor(new(id, "depot", 90));
        }
        return game;
    }

    private static EngineSession Reopen(EngineSession game, string slot, string? encoding = null)
    {
        string before = Show(game);
        game.Save();
        game.Dispose();
        var opened = EngineSession.Connect(Manifest(encoding), slot);
        Require(Show(opened) == before, "Reopening changed the items.");
        return opened;
    }

    private static void To(EngineSession game, long tick) => game.AdvanceAutonomy(new(tick, 512, game.ReadAutonomy(new()).Batch + 1));

    private static bool Lend(EngineSession game, string item, string eventId, long tick, string holder = "mule", string lender = "lead", long due = 1_000_000) =>
        game.BorrowAsset(new(item, "tool", "hub", lender, holder, "lab", eventId, tick, "depot", "good", due, [new("depot")], ["lead", "mate"]));

    private static bool Report(EngineSession game, string item, string eventId, long tick, string state, long revision, string condition = "good") =>
        game.ReportAssetState(new(item, eventId, "lab", tick, "depot", state == "missing" ? "missing" : condition, state, revision,
            PossessionConfirmed: state != "missing", RecipientId: state == "recovered" ? "lead" : null));

    private static AssetView Item(EngineSession game, string item) => game.AssetStatus(new(AssetId: item)).Assets.Single();

    /// <summary>Lends an item, loses it and gets it back: three events.</summary>
    private static void Round(EngineSession game, string item, string key, long tick, long revision = 1)
    {
        Lend(game, item, key + "-out", tick);
        Report(game, item, key + "-lost", tick, "missing", revision);
        Report(game, item, key + "-back", tick, "recovered", revision);
    }

    private static JsonObject Saved(string slot) =>
        BorrowedAssetsContract.ReadCheckpointRoot(slot, out _, out _)["behavior"]!["autonomy"]!["assets"]!.AsObject();

    private static void Forged(string slot, string message, Action<JsonObject> change, string expected = "borrowed asset checkpoint") =>
        ForgedSave(slot, message, (_, assets) => change(assets), expected);

    private static void ForgedSave(string slot, string message, Action<JsonObject, JsonObject> change, string expected)
    {
        string copy = slot + ".forged";
        File.Copy(slot, copy, overwrite: true);
        try { BorrowedAssetsContract.TamperAssetsAndExpectReject(Manifest(), copy, change, expected); }
        catch (Exception ex) { throw new Exception($"{message} {ex.Message}"); }
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("events", Events), ("one full tick", OneFullTick), ("half a tick", HalfATick), ("items", Items),
        ("items on loan", ItemsOnLoan), ("receipts", Receipts)
    ];

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (var (_, run) in Sections) run(root);
        Console.WriteLine("PASS: BorrowedAssetLimits (#332) full item lists drop old events and returned items, never what is still owed.");
    }

    private static void Events(string root)
    {
        foreach (string? encoding in new[] { null, "br2" })
        {
            string slot = Path.Combine(root, $"loan-events-{encoding ?? "plain"}.sim");
            var game = Start(slot, encoding);
            try
            {
                // An old loan needs three early events for as long as it lasts.
                bool Hand() => game.HandoffAsset(new("kept", "kept-hand", "tech", "mate", "lab", 1, "depot", "good", 1, PossessionConfirmed: true));
                bool Wear() => Report(game, "kept", "kept-worn", 1, "worn", 2, "worn");
                To(game, 1);
                Lend(game, "kept", "kept-out", 1, "tech");
                Hand();
                Wear();
                const int perTick = 100;
                long tick = 1;
                for (int round = 0; round < 40_000 / 3; round++)
                {
                    if (round % perTick == 0) To(game, ++tick);
                    Round(game, "rig", $"r{round}", tick, round + 1);
                    if (round % 3_000 == 2_999) game = Reopen(game, slot, encoding);
                }
                Require(Item(game, "rig") is { Status: "available", LoanRevision: 13_333 }, "Every loan must count.");
                Require(!Lend(game, "kept", "kept-out", 1, "tech") && !Hand() && !Wear(), "A repeat about an open loan must still do nothing.");
                Refused(game, () => Lend(game, "rig", "r1-out", 3), "Invalid asset borrow schedule.", "A dropped request must not come back.");
                game.Save();
                var saved = Saved(slot);
                int events = saved["usedEvents"]!.AsArray().Count;
                Require(events is > MaxEvents - PerCleanup and <= MaxEvents, $"The save holds {events} events.");
                To(game, tick + 1);
                game.Save();
                Require(Saved(slot)["eventsThisTick"] == null, "A quiet tick needs no count in the save.");
            }
            finally { game.Dispose(); }
        }
    }

    private static void OneFullTick(string root)
    {
        string slot = Path.Combine(root, "loan-tick.sim");
        var game = Start(slot);
        try
        {
            void Wear(int n, long tick) => Report(game, "rig", $"worn{n}", tick, "worn", 1, $"c{n}");
            To(game, 1);
            Lend(game, "rig", "out", 1);
            for (int i = 1; i < MaxEvents; i++) Wear(i, 1);
            for (int pass = 0; pass < 2; pass++)
            {
                Refused(game, () => Wear(MaxEvents, 1), "Asset event log limit reached.", "This tick's events must all stay.");
                Refused(game, () => Wear(1, 1), "Duplicate asset state event.", "A repeat in the same tick must still be recognized.");
                game = Reopen(game, slot);
            }
            Forged(slot, "A count above half the list was accepted.", a => a["eventsThisTick"] = MaxEvents / 2 + 1);

            // A save from an engine that kept no count: this tick's events stay until the next one.
            game.Dispose();
            var bare = BorrowedAssetsContract.ReadCheckpointRoot(slot, out bool compressed, out string header);
            bare["behavior"]!["autonomy"]!["assets"]!.AsObject().Remove("eventsThisTick");
            BorrowedAssetsContract.WriteAssets(slot, bare, compressed, header);
            game = EngineSession.Connect(Manifest(), slot);
            Refused(game, () => Wear(MaxEvents, 1), "Asset event log limit reached.", "An older save must keep this tick's events too.");

            To(game, 2);
            Wear(MaxEvents, 2);
            Refused(game, () => Wear(1, 1), "Invalid clock", "An event from the last tick must stay refused.");
            Require(Item(game, "rig").Condition == $"c{MaxEvents}", "The next tick must take events again.");
            game = Reopen(game, slot);
            Require(Saved(slot)["usedEvents"]!.AsArray().Count == MaxEvents - PerCleanup + 1, "One clean-up must drop exactly its share.");
            Forged(slot, "A count without an event in this tick was accepted.", a => a["assets"]![0]!["lastReport"]!["tick"] = 1);
        }
        finally { game.Dispose(); }
    }

    private static void HalfATick(string root)
    {
        // 20,000 events come first. The next tick may add events until those left from before are no longer sure to be enough.
        int Fill(string name, int reopenEvery)
        {
            string slot = Path.Combine(root, $"loan-half-{name}.sim");
            var game = Start(slot);
            try
            {
                int n = 0;
                void Wear(long tick) => Report(game, "rig", $"worn{n++}", tick, "worn", 1, $"c{n}");
                To(game, 1);
                Lend(game, "rig", "out", 1);
                while (n < 19_999) Wear(1);
                To(game, 2);
                int first = n;
                try
                {
                    while (n - first <= MaxEvents)
                    {
                        Wear(2);
                        if ((n - first) % reopenEvery == 0) game = Reopen(game, slot);
                    }
                }
                catch (ArgumentException ex) when (ex.Message.Contains("Asset event log limit reached.", StringComparison.Ordinal)) { }
                int added = --n - first;
                for (int i = first; i < n; i += 997)
                {
                    int old = i;
                    Refused(game, () => Report(game, "rig", $"worn{old}", 2, "worn", 1, $"c{old + 1}"), "Duplicate asset state event.",
                        "Every event of this tick must stay.");
                }
                To(game, 3);
                Wear(3);
                return added;
            }
            finally { game.Dispose(); }
        }
        int straight = Fill("straight", int.MaxValue), reopened = Fill("reopened", 1_500);
        Require(straight == 16_864 && reopened == straight, $"A reopened world took {reopened} events in one tick, a running one {straight}.");
    }

    private static void Items(string root)
    {
        string slot = Path.Combine(root, "loan-items.sim");
        var game = Start(slot);
        try
        {
            bool Known(string item) => game.AssetStatus(new(AssetId: item)).Assets.Length == 1;
            To(game, 1);
            Lend(game, "a-kept", "kept-out", 1, "tech");
            Lend(game, "a-lost", "lost-out", 1, "tech");
            Report(game, "a-lost", "lost-lost", 1, "missing", 1);
            for (int i = 2; i < MaxItems; i++) Round(game, $"t{i:D5}", $"t{i}", 1);
            LimitProbe.Room(game, "trackedAssets", 0);
            Refused(game, () => Lend(game, "extra", "extra-out", 1), "The limit 'trackedAssets' is reached: 4096.", "An item returned in this tick must stay.");
            To(game, 2);
            LimitProbe.Room(game, "trackedAssets", MaxItems - 2);
            Refused(game, () => Lend(game, "extra", "extra-out", 2, lender: "nobody"), "custody state", "A refused loan must not cost an item.");
            Refused(game, () => Lend(game, "extra", "t2-out", 2), "duplicate asset transfer event", "A refused loan must not cost an item.");
            Round(game, "t00005", "again", 2, revision: 2);
            Round(game, "extra", "extra", 2);
            Require(!Known("t00002") && Known("t00003"), "Of items returned together, the first by ID goes.");
            game = Reopen(game, slot);
            LimitProbe.Room(game, "trackedAssets", MaxItems - 4);
            Forged(slot, "Fewer items than a full list were accepted after a drop.", a => a["assets"]!.AsArray().RemoveAt(100));
            Forged(slot, "A negative count was accepted.", a => a["droppedAssets"] = -1);

            for (int i = 0; i < 2_000; i++)
            {
                if (i % 50 == 0) To(game, 3 + i / 50);
                Round(game, $"n{i:D5}", $"n{i}", 3 + i / 50);
                if (i % 700 == 699) game = Reopen(game, slot);
            }
            Require(game.AssetStatus().Assets.Length == MaxItems && Known("a-kept") && Known("a-lost"), "An item someone still owes must never go.");
            // t00005 was returned again in tick 2, so it outlasts the others from tick 1.
            Require(!Known("t02003") && Known("t02004") && Known("t00005"), "The item returned longest ago must go first.");
            Require(Lend(game, "t00002", "t2-new", 42) && Item(game, "t00002").LoanRevision == 1, "A dropped item can be lent as a new one.");
            Require(!Lend(game, "a-kept", "kept-out", 1, "tech"), "A repeat about an open loan must still do nothing.");
            game = Reopen(game, slot);
        }
        finally { game.Dispose(); }
    }

    private static void ItemsOnLoan(string root)
    {
        string slot = Path.Combine(root, "loan-all.sim");
        var game = Start(slot, workers: MaxItems / 16);
        try
        {
            To(game, 1);
            for (int i = 0; i < MaxItems; i++) Lend(game, $"t{i:D5}", $"t{i}", 1, $"w{i / 16:D3}");
            To(game, 2);
            LimitProbe.Room(game, "trackedAssets", 0);
            Refused(game, () => Lend(game, "extra", "extra", 2), "The limit 'trackedAssets' is reached: 4096.", "An item on loan must never go.");
            Report(game, "t00007", "lost", 2, "missing", 1);
            Report(game, "t00007", "back", 2, "recovered", 1);
            LimitProbe.Room(game, "trackedAssets", 0);
            Refused(game, () => Lend(game, "extra", "extra", 2), "The limit 'trackedAssets' is reached: 4096.", "An item returned in this tick must stay.");
            To(game, 3);
            LimitProbe.Room(game, "trackedAssets", 1);
            Lend(game, "extra", "extra", 3);
            Require(game.AssetStatus(new(AssetId: "t00007")).Assets.Length == 0, "The only returned item must make room.");
            game = Reopen(game, slot);
        }
        finally { game.Dispose(); }
    }

    private static void Receipts(string root)
    {
        string slot = Path.Combine(root, "loan-receipts.sim");
        var game = Start(slot);
        try
        {
            // A worker's last receipt names the item it brought back, long after that item is gone.
            game.ReportFacility(new("tech", "depot", "lab", 1, 0, true, true, []));
            Lend(game, "first", "first-out", 0, "tech", due: 1);
            long tick = 0;
            while (game.ReadAutonomy(new("tech")).Actor is not { Waiting: true, Step.Purpose: "returnAsset" })
            {
                Require(tick < 10, "The worker never brought the item back.");
                To(game, ++tick);
            }
            var step = game.ReadAutonomy(new("tech")).Actor!.Step!;
            var receipt = new HostResult("tech", step.Token, true)
            {
                Asset = new("first", "tech", step.Asset!.RecipientId, "depot", "good", "lab", 1, PossessionConfirmed: true)
            };
            string answer = JsonSerializer.Serialize(game.RespondAutonomy(receipt));
            Require(Item(game, "first").Status == "available", "The item must be back.");
            To(game, ++tick);
            for (int i = 1; i < MaxItems; i++) Round(game, $"t{i:D5}", $"t{i}", tick);
            Require(game.AssetStatus(new(AssetId: "first")).Assets.Length == 1, "A full list alone must not drop an item.");
            Round(game, "last", "last", tick);
            Require(game.AssetStatus(new(AssetId: "first")).Assets.Length == 0, "The first item must be gone.");
            game = Reopen(game, slot);
            Require(JsonSerializer.Serialize(game.RespondAutonomy(receipt)) == answer, "A repeated receipt must get the same answer.");
            Forged(slot, "A missing item was accepted without a drop.", a => a.Remove("droppedAssets"), "Asset proof differs");
            ForgedSave(slot, "An item dropped in the tick it came back was accepted.", (root, _) =>
                root["behavior"]!["autonomy"]!["minds"]!.AsArray().Single(m => (string?)m!["profile"]!["actorId"] == "tech")!["lastResult"]!["tick"] = tick, "Asset proof differs");

            // The same ID can come back as a new item and be returned again.
            To(game, tick + 1);
            Round(game, "first", "first-new", ++tick);
            game = Reopen(game, slot);
            Require(JsonSerializer.Serialize(game.RespondAutonomy(receipt)) == answer, "A new item with the same ID must not change the old answer.");
        }
        finally { game.Dispose(); }
    }
}
