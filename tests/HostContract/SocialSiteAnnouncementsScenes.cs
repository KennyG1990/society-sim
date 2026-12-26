#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Small scenes for rules of site announcements that no other test notices when they're gone (#371).</summary>
internal static class SocialSiteAnnouncementScenesContract
{
    public static void Check(string directory)
    {
        string root = Path.Combine(directory, "announcement-scenes");
        Directory.CreateDirectory(root);
        ClaimsLastAsLongAsNeeded(root);
        FreeAtTheEnd(root);
        DamagedSaves(root);
        NamesOfWhatNobodyHeard(root);
        TheEndIsTheEnd(root);
        TheEndOfTakingBack(root);
        TakenBackUnheard(root);
        ANameInTheWay(root);
        TakenBackOnce(root);
        TakenBackLater(root);
        GoneAtTheRightTick(root);
        TheClockIsKept(root);
        NotToldTwice(root);
        NotBeforeItCame(root);
        InTheFuture(root);
        Console.WriteLine("PASS: #371 site announcement scenes");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Refused(Action call, string what)
    {
        try { call(); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return; }
        throw new Exception($"{what} must be refused.");
    }

    private static readonly HostManifest Manifest = new(1, "w-scenes", ["actorIds", "witnesses"], ["identity", "social"]);

    private static EngineSession Town(string root, string name, params string[] people)
    {
        var game = EngineSession.Connect(Manifest, Path.Combine(root, $"{name}.sim"));
        foreach (string who in people) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
        return game;
    }

    private static EngineSession Reopened(EngineSession game, string root, string name)
    {
        game.Save();
        game.Dispose();
        return EngineSession.Connect(Manifest, Path.Combine(root, $"{name}.sim"));
    }

    private static SocialAnnouncementRequest Says(string id, long tick, string value, long learnUntil, string? occurrence = null, params string[] present) =>
        new(id, tick, "square", "gate", "state", value, learnUntil, 100, PresentActors: present) { Occurrence = occurrence };

    private static SocialAnnouncementRequest TakesBack(string id, long tick, string target, long learnUntil, params string[] present) =>
        new(id, tick, "square", LearnUntil: learnUntil, PresentActors: present) { Retracts = target };

    private static bool Knows(EngineSession game, string who, string id) =>
        game.ReadSocial(new(who)).Reports.Any(r => r.Origin == id);

    // One occurrence can only mean one thing, for as long as someone could still hear or know of it.
    private static void ClaimsLastAsLongAsNeeded(string root)
    {
        using (var game = Town(root, "seen", "ada", "bob"))
        {
            game.RecordSocial(new("saw", 0, "ada", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 100) { Occurrence = "gate-1" });
            game.AnnounceSocial(Says("a1", 1, "open", 5, "gate-1"));
            game.AnnounceSocial(Says("other", 6, "open", 50));
            Refused(() => game.AnnounceSocial(Says("a2", 7, "shut", 50, "gate-1")), "Another meaning of something ada saw");
        }
        using (var game = Town(root, "unheard", "ada", "bob"))
        {
            game.AnnounceSocial(Says("a1", 1, "open", 5, "gate-1"));
            Refused(() => game.AnnounceSocial(Says("a2", 4, "shut", 50, "gate-1")), "Another meaning while the first can be learned");
            Refused(() => game.AnnounceSocial(new("a3", 4, "square", "gate", "colour", "open", 50, 100, PresentActors: []) { Occurrence = "gate-1" }), "The same value for another question");
            Require(game.AnnounceSocial(Says("a4", 5, "shut", 50, "gate-1")).Applied, "Nobody can know of the first one any more, so its occurrence is free.");
        }
        using (var game = Town(root, "two", "ada", "bob"))
        {
            game.AnnounceSocial(Says("a1", 1, "open", 5, "gate-1"));
            game.AnnounceSocial(Says("a2", 1, "open", 20, "gate-1"));
            Refused(() => game.AnnounceSocial(Says("a3", 6, "shut", 50, "gate-1")), "Another meaning while the second can still be learned");
            game.RecordSocial(new("sky", 6, "ada", "see", Subject: "sky", Predicate: "is", Value: "blue"));
            Refused(() => game.AnnounceSocial(Says("a4", 7, "shut", 50, "gate-1")), "The same after the first has been cleared away");
        }
    }

    // At the tick when the last announcement ends, its occurrence is free, whether anything else has happened since or not (#476).
    private static void FreeAtTheEnd(string root)
    {
        foreach (bool news in new[] { false, true })
            foreach (bool reopen in new[] { false, true })
                foreach (long at in new long[] { 4, 5, 9 })
                    foreach (bool seen in new[] { false, true })
                    {
                        string name = $"end-{news}-{reopen}-{at}-{seen}", what = $"at {at}, other news: {news}, reopened: {reopen}, seen: {seen}";
                        var game = Town(root, name, "ada", "bob");
                        game.AnnounceSocial(Says("a1", 1, "open", 5, "gate-1"));
                        game.AnnounceSocial(new("mill", 1, "mill", "mill", "state", "open", 90, 100, PresentActors: []) { Occurrence = "mill-1" });
                        if (news) game.RecordSocial(new("sky", at, "bob", "see", Subject: "sky", Predicate: "is", Value: "blue"));
                        if (reopen) game = Reopened(game, root, name);
                        using (game)
                        {
                            void Shut()
                            {
                                if (seen) game.RecordSocial(new("saw", at, "ada", "see", Subject: "gate", Predicate: "state", Value: "shut", Until: 100) { Occurrence = "gate-1" });
                                else game.AnnounceSocial(Says("a2", at, "shut", 50, "gate-1"));
                            }
                            if (at < 5)
                            {
                                Refused(Shut, $"Another meaning while the first can be learned ({what})");
                                continue;
                            }
                            Shut();
                            // Now it means the new thing, and the old one is gone for good.
                            Refused(() => game.AnnounceSocial(Says("a3", at, "open", 50, "gate-1")), $"The old meaning ({what})");
                            Require(game.LearnAnnouncements(new("bob", "square", at)).Delivered == (seen ? 0 : 1), $"Bob can only learn the new one ({what}).");
                            Require(game.ReadSocial(new("bob")).Reports.Where(r => r.Subject == "gate").All(r => r.Value == "shut"), $"Bob learned the old one ({what}).");
                            game.AnnounceSocial(Says("a4", 60, "shut", 70, "gate-1"));
                            Refused(() => game.AnnounceSocial(Says("a5", 60, "open", 70, "gate-1")), $"The old meaning, later ({what})");
                        }
                    }
        // A refused call changes nothing: what has ended by then can still be learned before.
        using var town = Town(root, "end-refused", "ada", "bob");
        town.AnnounceSocial(Says("a1", 1, "open", 5, "gate-1"));
        town.AnnounceSocial(Says("a2", 1, "open", 20, "gate-1"));
        Refused(() => town.AnnounceSocial(Says("a3", 6, "shut", 50, "gate-1")), "Another meaning while the second can still be learned");
        Refused(() => town.RecordSocial(new("saw", 6, "ada", "see", Subject: "gate", Predicate: "state", Value: "shut", Until: 100) { Occurrence = "gate-1" }), "The same for something seen");
        Require(town.LearnAnnouncements(new("bob", "square", 4)).AnnouncementIds.SequenceEqual(["a1"]), "Bob is still in time for the first one.");
    }

    private static void DamagedSaves(string root)
    {
        using (var game = Town(root, "damaged", "ada", "bob"))
        {
            game.AnnounceSocial(Says("a1", 1, "open", 20));
            game.AnnounceSocial(Says("a2", 2, "shut", 20));
            game.RecordSocial(new("sky", 5, "bob", "see", Subject: "sky", Predicate: "is", Value: "blue"));
            game.Save();
        }
        string slot = Path.Combine(root, "damaged.sim");
        static JsonArray Rows(JsonObject save) => save["social"]!["announcements"]!.AsArray();
        void Refuse(Action<JsonObject> edit) => SaveEdits.Refuse(Manifest, slot, "Invalid social event, provenance, time or audience.", edit);
        Refuse(save =>
        {
            var first = Rows(save)[0]!;
            Rows(save).RemoveAt(0);
            Rows(save).Add(first);
        });
        foreach (int confidence in new[] { 0, -1, 101 }) Refuse(save => Rows(save)[0]!["confidence"] = confidence);
        foreach (int confidence in new[] { 1, 100 }) SaveEdits.Open(Manifest, slot, save => Rows(save)[0]!["confidence"] = confidence);
        // It's tick 5. What ends now has ended.
        foreach (int until in new[] { 3, 5 }) Refuse(save => Rows(save)[0]!["learnUntil"] = until);
        SaveEdits.Open(Manifest, slot, save => Rows(save)[0]!["learnUntil"] = 6);
    }

    // What nobody heard leaves nothing behind. What someone heard keeps its name.
    private static void NamesOfWhatNobodyHeard(string root)
    {
        foreach (bool reopen in new[] { false, true })
        {
            string name = $"names-{reopen}";
            var game = Town(root, name, "ada", "bob");
            game.AnnounceSocial(Says("unheard", 1, "open", 5));
            game.AnnounceSocial(Says("heard", 1, "shut", 5, null, "ada"));
            game.AnnounceSocial(TakesBack("back", 2, "heard", 5));
            game.AnnounceSocial(Says("later", 5, "open", 50));
            if (reopen) game = Reopened(game, root, name);
            using (game)
            {
                Refused(() => game.AnnounceSocial(Says("heard", 6, "open", 50)), $"The name of something ada knows (reopened: {reopen})");
                Require(game.AnnounceSocial(Says("unheard", 6, "shut", 50)).Applied, $"The name of what nobody heard is free (reopened: {reopen}).");
                Require(game.AnnounceSocial(TakesBack("again", 6, "heard", 50, "ada")).Recipients.SequenceEqual(["ada"]),
                    $"Nobody heard that it was taken back, so it can be taken back again (reopened: {reopen}).");
            }
        }
    }

    // What can be done with an announcement that has ended is the same whether anything else has happened since or not (#488).
    private static void TheEndIsTheEnd(string root)
    {
        foreach (bool news in new[] { false, true })
            foreach (bool reopen in new[] { false, true })
                foreach (long at in new long[] { 4, 5, 9 })
                    foreach (bool heard in new[] { false, true })
                        foreach (string act in new[] { "take back", "say again", "say something else", "see", "take something back" })
                        {
                            string name = $"over-{news}-{reopen}-{at}-{heard}-{act}", what = $"{act} at {at}, other news: {news}, reopened: {reopen}, heard: {heard}";
                            var game = Town(root, name, "ada", "bob");
                            game.AnnounceSocial(new("mill", 1, "square", "mill", "state", "open", 90, 100, PresentActors: ["bob"]));
                            game.AnnounceSocial(Says("a1", 1, "open", 5, null, heard ? ["ada"] : []));
                            if (news) game.RecordSocial(new("sky", at, "bob", "see", Subject: "sky", Predicate: "is", Value: "blue"));
                            if (reopen) game = Reopened(game, root, name);
                            using (game)
                            {
                                Action call = act switch
                                {
                                    "take back" => () => game.AnnounceSocial(TakesBack("r1", at, "a1", 50, "ada")),
                                    "say again" => () => game.AnnounceSocial(Says("a1", at, "open", 50, null, "bob")),
                                    "say something else" => () => game.AnnounceSocial(Says("a1", at, "shut", 50, null, "bob")),
                                    "see" => () => game.RecordSocial(new("a1", at, "bob", "see", Subject: "gate", Predicate: "state", Value: "shut", Until: 100)),
                                    _ => () => game.AnnounceSocial(TakesBack("a1", at, "mill", 50, "bob"))
                                };
                                // Before it ends, or if somebody heard it, its ID stays its own and it can be taken back. Otherwise it's as if it had never been.
                                bool kept = at < 5 || heard;
                                if (kept != (act == "take back"))
                                {
                                    Refused(call, what);
                                    // A refused call changes nothing.
                                    if (at < 5 || !news) Require(game.LearnAnnouncements(new("bob", "square", 4)).AnnouncementIds.Contains("a1"), $"Bob is still in time for it ({what}).");
                                    continue;
                                }
                                call();
                                if (act == "take back") Require(Knows(game, "ada", "r1") == heard, $"Ada hears that it isn't true any more ({what}).");
                                else Require(game.ReadSocial(new("bob")).Reports.Single(r => r.Origin == "a1") is var got && (act == "take something back" ? got.Retracts == "mill" : got.Value == (act == "say again" ? "open" : "shut")), $"Bob knows the new one ({what}).");
                                game.RecordSocial(new("rain", 60, "bob", "see", Subject: "sky", Predicate: "is", Value: "grey"));
                                Reopened(game, root, name).Dispose();
                            }
                        }
    }

    // The same for the one that takes something back.
    private static void TheEndOfTakingBack(string root)
    {
        foreach (bool news in new[] { false, true })
            foreach (bool reopen in new[] { false, true })
                foreach (long at in new long[] { 7, 8, 9 })
                    foreach (bool heard in new[] { false, true })
                    {
                        string name = $"back-{news}-{reopen}-{at}-{heard}", what = $"at {at}, other news: {news}, reopened: {reopen}, heard: {heard}";
                        var game = Town(root, name, "ada", "bob");
                        game.AnnounceSocial(Says("a1", 1, "open", 5, null, "ada", "bob"));
                        game.AnnounceSocial(TakesBack("r1", 6, "a1", 8, heard ? ["ada"] : []));
                        if (news) game.RecordSocial(new("sky", at, "bob", "see", Subject: "sky", Predicate: "is", Value: "blue"));
                        if (reopen) game = Reopened(game, root, name);
                        using (game)
                        {
                            void Again() => game.AnnounceSocial(TakesBack("r2", at, "a1", 50, "bob"));
                            if (at < 8 || heard)
                            {
                                Refused(Again, $"Taking it back twice ({what})");
                                continue;
                            }
                            Again();
                            Require(Knows(game, "bob", "r2") && !Knows(game, "ada", "r2"), $"Bob hears that it isn't true any more ({what}).");
                            // Its own ID is free, too.
                            game.AnnounceSocial(Says("r1", at, "shut", 50, null, "ada"));
                            Require(Knows(game, "ada", "r1"), $"Ada hears the new one ({what}).");
                            Reopened(game, root, name).Dispose();
                        }
                    }
    }

    // The ID of what was taken back is taken for as long as somebody can still hear that it was.
    private static void TakenBackUnheard(string root)
    {
        foreach (bool news in new[] { false, true })
            foreach (bool reopen in new[] { false, true })
                foreach (long at in new long[] { 3, 5, 7, 8 })
                    foreach (string act in new[] { "say", "see" })
                    {
                        string name = $"unheard-{news}-{reopen}-{at}-{act}", what = $"{act} at {at}, other news: {news}, reopened: {reopen}";
                        var game = Town(root, name, "ada", "bob");
                        game.AnnounceSocial(Says("a1", 1, "open", 5));
                        game.AnnounceSocial(TakesBack("r1", 2, "a1", 8));
                        if (news) game.RecordSocial(new("sky", at, "bob", "see", Subject: "sky", Predicate: "is", Value: "blue"));
                        if (reopen) game = Reopened(game, root, name);
                        using (game)
                        {
                            void Again()
                            {
                                if (act == "say") game.AnnounceSocial(Says("a1", at, "shut", 50, null, "bob"));
                                else game.RecordSocial(new("a1", at, "bob", "see", Subject: "gate", Predicate: "state", Value: "shut", Until: 100));
                            }
                            if (at < 8)
                            {
                                Refused(Again, what);
                                continue;
                            }
                            Again();
                            Require(Knows(game, "bob", "a1"), $"Bob knows the new one ({what}).");
                        }
                    }
    }

    // The engine names the message that somebody hears. If that name is taken, the announcement is refused and leaves nothing behind.
    private static void ANameInTheWay(string root)
    {
        string message;
        using (var game = Town(root, "message", "ada", "bob"))
        {
            game.AnnounceSocial(Says("a1", 1, "open", 5, null, "bob"));
            game.Save();
            message = (string)SaveEdits.Read(Path.Combine(root, "message.sim"))["social"]!["events"]!.AsArray().Single(e => (string)e!["kind"]! == "announceDelivery")!["eventId"]!;
        }
        foreach (bool takenBack in new[] { false, true })
        {
            using var game = Town(root, $"in-the-way-{takenBack}", "ada", "bob");
            game.RecordSocial(new(message, 1, "ada", "see", Subject: "sky", Predicate: "is", Value: "blue"));
            game.AnnounceSocial(Says("a1", 2, "open", 5));
            if (takenBack) game.AnnounceSocial(TakesBack("r1", 3, "a1", 8));
            Refused(() => game.AnnounceSocial(Says("a1", 9, "shut", 50, null, "bob")), $"A message whose name is taken (taken back before: {takenBack})");
            Require(game.AnnounceSocial(Says("a1", 9, "shut", 50)).Applied, $"What's refused leaves nothing behind (taken back before: {takenBack}).");
        }
    }

    private static void TakenBackOnce(string root)
    {
        var game = Town(root, "once", "ada", "bob");
        game.AnnounceSocial(Says("a1", 1, "open", 20, null, "ada", "bob"));
        game.AnnounceSocial(TakesBack("r1", 2, "a1", 20, "ada"));
        Refused(() => game.AnnounceSocial(TakesBack("r2", 3, "a1", 20, "bob")), "Taking the same thing back twice");
        // What was refused left nothing behind, so the save opens.
        game = Reopened(game, root, "once");
        Require(game.LearnAnnouncements(new("bob", "square", 4)).AnnouncementIds.SequenceEqual(["r1"]), "bob learns the first one.");
        game.Dispose();
    }

    // An announcement that can't be learned any more can still be taken back, because people still believe it.
    private static void TakenBackLater(string root)
    {
        foreach (bool reopen in new[] { false, true })
        {
            string name = $"later-{reopen}";
            var game = Town(root, name, "ada", "bob");
            game.AnnounceSocial(Says("a1", 1, "open", 5, null, "ada"));
            game.AnnounceSocial(Says("other", 9, "open", 10));
            if (reopen) game = Reopened(game, root, name);
            using (game)
            {
                Require(game.AnnounceSocial(TakesBack("r1", 10, "a1", 20, "ada", "bob")).Recipients.SequenceEqual(["ada"]), $"ada hears that it's no longer true (reopened: {reopen}).");
            }
        }
    }

    // Gone exactly at learnUntil, also when several end one after the other. A save in between opens.
    private static void GoneAtTheRightTick(string root)
    {
        // Saved and opened after every tick, or only at the end.
        foreach (long stop in (long[])[0, .. Enumerable.Range(2, 12).Select(i => (long)i)])
        {
            string name = $"ends-{stop}";
            var game = Town(root, name, "ada", "bob");
            long[] ends = [9, 4, 6, 6, 12];
            for (int i = 0; i < ends.Length; i++) game.AnnounceSocial(Says($"a{i}", 1, $"v{i}", ends[i]));
            for (long tick = 2; tick <= (stop == 0 ? 13 : stop); tick++)
            {
                // Anything social moves the clock, not only announcements.
                game.RecordSocial(new($"saw{tick}", tick, "ada", "see", Subject: "sky", Predicate: "is", Value: $"c{tick}", Until: tick + 1));
                string who = $"new{tick}";
                game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
                if (stop == 0 || tick == stop) game = Reopened(game, root, name);
                string[] left = [.. ends.Select((end, i) => (end, i)).Where(x => x.end > tick).Select(x => $"a{x.i}")];
                Require(game.LearnAnnouncements(new(who, "square", tick)).AnnouncementIds.Order(StringComparer.Ordinal).SequenceEqual(left), $"At {tick} someone can learn {string.Join(", ", left)}.");
            }
            game.Dispose();
        }
    }

    private static void TheClockIsKept(string root)
    {
        var game = Town(root, "clock", "ada", "bob");
        game.RecordSocial(new("saw", 1, "ada", "see", Subject: "sky", Predicate: "is", Value: "blue"));
        game.AnnounceSocial(Says("a1", 8, "open", 50));
        using var again = Reopened(game, root, "clock");
        Refused(() => again.AnnounceSocial(Says("a2", 7, "shut", 50)), "An announcement from before the last one");
        Refused(() => again.RecordSocial(new("late", 7, "ada", "see", Subject: "sky", Predicate: "is", Value: "grey")), "Something seen before the last announcement");
    }

    // Who already knows of an occurrence isn't told by others, neither by message nor in a talk.
    private static void NotToldTwice(string root)
    {
        foreach (bool same in new[] { true, false })
        {
            string? other = same ? "gate-1" : null;
            var manifest = new HostManifest(1, "w-road", ["actorIds", "witnesses"], ["identity", "social", "network"]);
            using var game = EngineSession.Connect(manifest, Path.Combine(root, $"courier-{same}.sim"));
            foreach (string who in new[] { "ada", "bob" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
            game.DefineSettlement(new("farm", 0, "farm"));
            game.DefineSettlement(new("town", 0, "square"));
            game.DefineRoute(new("path", 0, "road", "farm", "square", 2, 1));
            game.AnnounceSocial(Says("a1", 1, "open", 5, "gate-1", "bob"));
            game.RecordSocial(new("saw", 2, "ada", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 100) { Occurrence = other });
            game.SendDelayedMessage(new("letter", 2, "ada", "bob", "farm", "square", RouteId: "road", SourceEventId: "saw"));
            game.DeliverDelayedMessages(new("post", 6));
            Require(Knows(game, "bob", "saw") == !same, $"bob {(same ? "already knows" : "didn't know")} what ada writes.");
        }
        foreach (bool same in new[] { true, false })
        {
            var manifest = new HostManifest(1, "w-talk", ["actorIds", "witnesses", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]);
            using var game = EngineSession.Connect(manifest, Path.Combine(root, $"talk-{same}.sim"));
            game.DefineNeed(new("rest", 100, 1));
            game.DefineResource(new("seat", 10));
            game.DefineAction(new("sit", 1, "seat", 1, 1, [new("rest", 30)]));
            game.SupplyTarget(new("bench", "seat", 10, 1));
            game.SetupAutonomy(new([new("square", [], ["bench"])]));
            foreach (string who in new[] { "ada", "bob" })
            {
                game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
                game.AddNeed(new(who, "rest", 100));
                game.EnrollActor(new(who, "square"));
                game.RecordSocial(new($"talk-{who}", 0, who, "talk", Value: "on"));
            }
            game.AnnounceSocial(Says("a1", 0, "open", 5, "gate-1", "bob"));
            game.RecordSocial(new("saw", 0, "ada", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 100) { Occurrence = same ? "gate-1" : null });
            for (long tick = 1; tick <= 20; tick++) game.AdvanceAutonomy(new(tick, 64, tick));
            Require(Knows(game, "bob", "saw") == !same, $"bob {(same ? "already knows" : "didn't know")} what ada tells.");
        }
    }

    // Looking back, something counts until the tick at which its end was heard.
    private static void NotBeforeItCame(string root)
    {
        using var game = Town(root, "back", "ada", "bob");
        game.AnnounceSocial(Says("a1", 1, "open", 20, null, "ada"));
        game.AnnounceSocial(TakesBack("r1", 5, "a1", 20, "ada"));
        bool Tells(long at) => game.ReadTellable(new("ada", "bob", at)).Reports.Any(i => i.Origin == "a1");
        Require(Tells(4) && !Tells(5), "At 4 ada could still tell it, at 5 no longer.");
    }

    private static void InTheFuture(string root)
    {
        var manifest = new HostManifest(1, "w-now", ["actorIds", "witnesses", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]);
        using var game = EngineSession.Connect(manifest, Path.Combine(root, "now.sim"));
        game.DefineNeed(new("rest", 100, 1));
        game.SetupAutonomy(new([new("square", [], [])]));
        game.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
        game.AddNeed(new("ada", "rest", 100));
        game.EnrollActor(new("ada", "square"));
        game.AdvanceAutonomy(new(3, 64, 1));
        Refused(() => game.AnnounceSocial(new("a1", 4, "square", "gate", "state", "open", 50, 100)), "An announcement from the next tick");
        Require(game.AnnounceSocial(new("a1", 3, "square", "gate", "state", "open", 50, 100)).Recipients.SequenceEqual(["ada"]), "One from now is heard.");
    }
}
