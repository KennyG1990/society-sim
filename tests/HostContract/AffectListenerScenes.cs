#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

// #469: exact scenes for what a listener learns about somebody's feelings. The twin worlds in
// AffectListenerPrivacy compare two answers; these say what the answer has to be.
internal static class AffectListenerScenesContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(string world, string? encoding) =>
        new(1, world, ["actorIds", "witnesses"], ["identity", "memory", "social", "affect", "retrieval"])
        {
            CheckpointEncoding = encoding,
            Compaction = encoding == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null
        };

    private static void InBothEncodings(string directory, string name, Action<EngineSession> setup, Action<EngineSession> check)
    {
        foreach (string? encoding in new[] { null, "br2" })
        {
            string slot = Path.Combine(directory, $"{name}-{encoding ?? "plain"}.sim");
            var manifest = Manifest(name, encoding);
            using (var s = EngineSession.Connect(manifest, slot))
            {
                foreach (string who in new[] { "ann", "bob", "cyd", "dee" }) Join(s, who);
                setup(s);
                check(s);
                s.Save();
            }
            using var again = EngineSession.Connect(manifest, slot);
            check(again);
        }
    }

    private static void Join(EngineSession s, string who) => s.BindActor(new(who, who, "person", Capabilities: ["witness"]));

    private static void Feels(EngineSession s, string id, long tick, string who, string kind, int intensity, bool secret, params string[] others)
    {
        s.Observe(new("saw-" + id, tick, id, [who, .. others], Site: "hub", Kind: kind));
        s.RecordAffect(new(id, tick, who, kind, "saw-" + id, Site: "hub", Intensity: intensity, Private: secret));
    }

    private static ActorAffectView Seen(EngineSession s, string who, long tick, string? by) => s.AffectStatus(new(who, tick, by)).Actors.Single();

    private static void Same(ActorAffectView got, (int Stress, int Grief, int Resentment, int Morale) want, string what) =>
        Require((got.Stress, got.Grief, got.Resentment, got.Morale) == want, $"{what}: ({got.Stress}, {got.Grief}, {got.Resentment}, {got.Morale}) instead of {want}.");

    // Everything that isn't private counts in full, up to the limits, and wears off as usual.
    private static void ExactNumbers(string directory) => InBothEncodings(directory, "exact", s =>
    {
        Feels(s, "loss", 0, "ann", "bereavement", 3, false, "bob");
        for (int i = 0; i < 3; i++) Feels(s, "betrayed" + i, 0, "ann", "betrayal", 3, false, "bob");
        Feels(s, "secret", 0, "ann", "bereavement", 1, true);
        s.SupportAffect(new("kind", 0, "bob", "dee", Strength: 1));
        Feels(s, "later", 10, "ann", "hardship", 1, false, "bob");
    }, s =>
    {
        Same(Seen(s, "ann", 0, "bob"), (78, 42, 100, 0), "What Bob sees");
        Same(Seen(s, "ann", 0, "ann"), (86, 56, 100, 0), "What Ann feels");
        Same(Seen(s, "ann", 0, null), (86, 56, 100, 0), "What the host sees");
        Same(Seen(s, "ann", 5, "bob"), (68, 40, 95, 5), "What Bob sees later");
        Same(Seen(s, "ann", 10, "bob"), (68, 37, 90, 4), "After the next event");
        Same(Seen(s, "dee", 0, "bob"), (0, 0, 0, 56), "Support doesn't push stress below zero");
    });

    // Bob was there. He may know what happened, but not that Ann feels it.
    private static void HeWasThere(string directory) => InBothEncodings(directory, "there", s =>
    {
        Feels(s, "storm", 0, "ann", "hardship", 1, false, "bob");
        Feels(s, "secret", 0, "ann", "betrayal", 2, true, "bob");
    }, s =>
    {
        var bob = Seen(s, "ann", 0, "bob");
        Require(bob.VisibleCauses.Select(c => c.EventId).SequenceEqual(["storm"]), $"Bob is shown {string.Join(", ", bob.VisibleCauses.Select(c => c.EventId))}.");
        Same(bob, (10, 0, 0, 44), "What Bob sees");
        Require(!s.ReadAccount(new("ann", 0, new("persona", "affect/ann/summary"), ListenerId: "bob"))!.Text.Contains("secret", StringComparison.Ordinal), "The summary for Bob names the secret.");
        Require(Seen(s, "ann", 0, "ann").VisibleCauses.Length == 2, "Ann knows both.");
    });

    // Whoever has only private events is missing from everybody's list but their own and the host's.
    private static void TheirOwnList(string directory)
    {
        static string Names(EngineSession s, long tick, string? by) => string.Join(" ", s.AffectStatus(new(AsOfTick: tick, ListenerId: by)).Actors.Select(a => a.ActorId));
        InBothEncodings(directory, "list", s =>
        {
            Feels(s, "storm", 0, "ann", "hardship", 1, false);
            Feels(s, "secret", 0, "bob", "betrayal", 1, true);
        }, s => Require((Names(s, 0, "bob"), Names(s, 0, "cyd"), Names(s, 0, null)) == ("ann bob", "ann", "ann bob"),
            $"Bob: {Names(s, 0, "bob")}. Cyd: {Names(s, 0, "cyd")}. Host: {Names(s, 0, null)}."));
        // The same with daily mood, for those who came after the policy.
        InBothEncodings(directory, "list-daily", s =>
        {
            s.DefineMoodCause(new("dread", -20, 20, Private: true));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1));
            Join(s, "eve");
            s.RecordMoodCause(new("m1", 0, "eve", "dread"));
        }, s => Require((Names(s, 0, "eve"), Names(s, 0, "bob"), Names(s, 0, null)) == ("ann bob cyd dee eve", "ann bob cyd dee", "ann bob cyd dee eve"),
            $"Eve: {Names(s, 0, "eve")}. Bob: {Names(s, 0, "bob")}. Host: {Names(s, 0, null)}."));
        // A loss that is private touches Eve, but nobody else learns that.
        InBothEncodings(directory, "list-loss", s =>
        {
            s.DefineMoodCause(new("loss", -30, 50, Private: true));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1,
                LossSpread: new("loss", CloseFriendAffinity: 10, CloseFriendTrust: 60)));
            Join(s, "eve");
            for (int i = 0; i < 5; i++)
            {
                s.RecordSocial(new($"h{i}", 0, "ann", "help", Other: "eve"));
                s.RecordSocial(new($"g{i}", 0, "eve", "help", Other: "ann"));
            }
            s.RecordMoodCause(new("m1", 0, "ann", "loss", SpreadByRelation: true));
        }, s =>
        {
            Require(Seen(s, "eve", 0, "eve").Reasons!.Any(r => r.Code == "loss"), "Setup: the loss must reach Eve.");
            Require((Names(s, 0, "bob"), Names(s, 0, null)) == ("ann bob cyd dee", "ann bob cyd dee eve"), $"Bob: {Names(s, 0, "bob")}. Host: {Names(s, 0, null)}.");
        });
    }

    // The summary carries the time of the latest event the reader may know, and none from later than asked.
    private static void WhenTheSummaryIsFrom(string directory) => InBothEncodings(directory, "summary", s =>
    {
        Feels(s, "storm", 1, "ann", "hardship", 1, false);
        Feels(s, "secret", 4, "ann", "betrayal", 1, true);
        Feels(s, "flood", 8, "ann", "hardship", 1, false);
    }, s =>
    {
        long? From(long tick, string by) => s.ReadAccount(new("ann", tick, new("persona", "affect/ann/summary"), ListenerId: by))?.Citation?.Tick;
        foreach (var (tick, own, bob) in new (long, long?, long?)[] { (0, null, null), (1, 1, 1), (4, 4, 1), (7, 4, 1), (8, 8, 8), (12, 8, 8) })
            Require((From(tick, "ann"), From(tick, "bob")) == (own, bob), $"At tick {tick} Ann's is from {From(tick, "ann")}, Bob's from {From(tick, "bob")}.");
    });

    // When a private event happened must not show, neither in the tick of the answer nor in what a question without a tick means.
    private static void WhenItHappened(string directory)
    {
        foreach (bool secret in new[] { false, true })
            InBothEncodings(directory, "clock-" + secret, s =>
            {
                Feels(s, "storm", 2, "ann", "hardship", 3, false);
                if (secret) Feels(s, "secret", 10, "ann", "recognition", 1, true);
            }, s =>
            {
                foreach (long tick in new long[] { 0, 9, 10, 30 })
                    Require(s.AffectStatus(new("ann", tick, "bob")).Tick == tick, $"The answer for tick {tick} is dated {s.AffectStatus(new("ann", tick, "bob")).Tick}.");
                foreach (string? who in new[] { "ann", null })
                {
                    var now = s.AffectStatus(new(who, ListenerId: "bob"));
                    Require(now.Tick == 2 && now.Actors.Single() is { Tick: 2, Stress: 30, Morale: 32 }, $"Without a tick Bob gets {now.Tick}: {now.Actors.Single()}.");
                }
                long latest = secret ? 10 : 2;
                Require(s.AffectStatus(new("ann")).Tick == latest && s.AffectStatus(new("ann", 0)).Tick == latest, "The host still sees when the latest event was.");
                Require(s.AffectStatus(new("ann", ListenerId: "ann")).Tick == latest, "So does Ann.");
            });
        // Support is never private, and one's own private events are no secret to oneself.
        InBothEncodings(directory, "clock-more", s =>
        {
            Feels(s, "storm", 2, "ann", "hardship", 3, false);
            s.SupportAffect(new("kind", 5, "cyd", "dee", Strength: 1));
            Feels(s, "secret", 7, "bob", "hardship", 1, true);
            Feels(s, "secret2", 9, "ann", "hardship", 1, true);
        }, s => Require((s.AffectStatus(new(ListenerId: "cyd")).Tick, s.AffectStatus(new(ListenerId: "bob")).Tick, s.AffectStatus(new(ListenerId: "ann")).Tick, s.AffectStatus().Tick) == (5, 7, 9, 9),
            "Everybody's latest tick is the latest that isn't private, or their own."));
        // The daily clock moves with private causes too. So a listener has to name the tick, whether there is one or not.
        foreach (bool secret in new[] { false, true })
            InBothEncodings(directory, "clock-daily-" + secret, s =>
            {
                s.DefineMoodCause(new("dread", -20, 20, Private: true));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1));
                if (secret) s.RecordMoodCause(new("m1", 3, "ann", "dread"));
            }, s =>
            {
                foreach (string by in new[] { "bob", "ann" })
                {
                    string? refused = null;
                    try { s.AffectStatus(new("ann", ListenerId: by)); }
                    catch (ArgumentException e) { refused = e.Message; }
                    Require(refused?.Contains("Supply asOfTick", StringComparison.Ordinal) == true, $"Without a tick {by} gets: {refused ?? "an answer"}.");
                }
                var bob = s.AffectStatus(new("ann", 4, "bob"));
                Require(bob.Tick == 4 && bob.Actors.Single() is { Morale: 50, TargetMorale: 50 }, $"Bob gets {bob.Tick}: {bob.Actors.Single()}.");
                Require(s.AffectStatus(new("ann")).Tick == (secret ? 3 : 0), "The host needn't name one.");
            });
    }

    // Everybody hears of a death. Nobody who is gone can still be a secret.
    private static void DamagedSave(string directory)
    {
        string slot = Path.Combine(directory, "gone.sim");
        var manifest = Manifest("gone", null);
        using (var s = EngineSession.Connect(manifest, slot))
        {
            Join(s, "ann");
            Join(s, "bob");
            s.RecordLifecycle(new("in", 0, "bob", "arrive", HomeSite: "hub"));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1));
            s.RecordLifecycle(new("out", 2, "bob", "death", HomeSite: "hub"));
            s.Save();
        }
        SaveEdits.Refuse(manifest, slot, "Inconsistent privateOnly flag", save =>
        {
            var daily = save["affect"]!["daily"]!.AsObject();
            var bob = daily["actors"]!.AsArray().Single(a => (string?)a!["actorId"] == "bob")!.AsObject();
            Require((bool?)bob["departed"] == true, "Setup: Bob must be gone.");
            bob["privateOnly"] = true;
            var image = JsonSerializer.Deserialize<AffectDailyImage>(daily.ToJsonString(), EngineSession.Json)! with { Digest = "" };
            daily["digest"] = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(image, EngineSession.Json)));
        });
    }

    public static void Check(string directory)
    {
        ExactNumbers(directory);
        HeWasThere(directory);
        TheirOwnList(directory);
        WhenTheSummaryIsFrom(directory);
        WhenItHappened(directory);
        DamagedSave(directory);
        Console.WriteLine("PASS: #469 what a listener learns about feelings, in exact numbers");
    }
}
