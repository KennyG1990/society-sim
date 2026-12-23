#nullable enable
using SocietySim.Hosting;

internal static class RetrievalOrderAndRecallFiltersContract
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? contains = null) where T : Exception
    {
        try
        {
            attempt();
        }
        catch (T ex)
        {
            if (contains != null && !ex.Message.Contains(contains, StringComparison.Ordinal))
                throw new Exception($"Expected '{contains}' in {typeof(T).Name}, got '{ex.Message}'.");
            return;
        }
        catch (Exception ex)
        {
            throw new Exception($"Expected {typeof(T).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
        throw new Exception($"Expected {typeof(T).Name}, but call succeeded.");
    }

    public static void Check(string root)
    {
        CheckSearchContextOrderAndPrivacy(root);
        CheckRecallFiltersAndPersistence(root);
        Console.WriteLine("PASS: #368 newest/oldest order in searchContext, link/privacy/refusal guards, and filtered recall across 300+ observations & reload.");
    }

    private static void CheckSearchContextOrderAndPrivacy(string root)
    {
        string slot = Path.Combine(root, "retrieval-order.sim");
        var mf = new HostManifest(1, "w-ret-order", ["actorIds", "witnesses"], ["memory", "retrieval", "chronicle"])
        {
            RetrievalDomains = ["memory", "lore", "intelligence", "report", "event", "turn"]
        };
        using var s = EngineSession.Connect(mf, slot);
        foreach (string actor in new[] { "clerk", "other", "alice", "bob" }) s.RegisterActor(actor);

        // 40 observations about subject "hero" (identical text to ensure no collapse drops distinct events)
        for (int t = 1; t <= 40; t++)
        {
            s.Observe(new($"obs-{t:D2}", t, "Routine checkpoint logged at the north gate.", ["clerk"],
                Site: "gate", Kind: t % 2 == 0 ? "visit" : "patrol", Subject: "hero"));
        }

        // Different actor's observations must never appear
        s.Observe(new("other-obs", 45, "Routine checkpoint logged by other actor.", ["other"],
            Site: "gate", Kind: "visit", Subject: "hero"));

        // 40 observations about "hero", limit 8 -> newest & oldest exact ticks even with unrelated question & unseen serial token
        var newest8 = s.SearchContext(new("clerk", "summary for UNSEEN-99", 50, Subject: "hero", Limit: 8) { Order = "newest" });
        Require(newest8.Method == "newest" && newest8.Eligible == 40 && newest8.WithVectors == 0 &&
                newest8.Hits.Select(h => h.Evidence.Tick).SequenceEqual([40L, 39L, 38L, 37L, 36L, 35L, 34L, 33L]),
            "Order='newest' did not return the 8 latest ticks for subject.");

        var oldest8 = s.SearchContext(new("clerk", "summary for UNSEEN-99", 50, Subject: "hero", Limit: 8) { Order = "oldest" });
        Require(oldest8.Method == "oldest" && oldest8.Eligible == 40 && oldest8.WithVectors == 0 &&
                oldest8.Hits.Select(h => h.Evidence.Tick).SequenceEqual([1L, 2L, 3L, 4L, 5L, 6L, 7L, 8L]),
            "Order='oldest' did not return the 8 earliest ticks for subject.");

        // Combined filters restrict the pool before chronological slice
        var visitOldest = s.SearchContext(new("clerk", "summary", 10, Domain: "memory", Site: "gate", Kind: "visit", Subject: "hero", Limit: 3)
        {
            Order = "oldest"
        });
        Require(visitOldest.Hits.Select(h => h.Evidence.Tick).SequenceEqual([2L, 4L, 6L]),
            "Combined filters + oldest ordering failed.");

        // Same-tick tie breaks strictly by ordinal ID then Domain
        s.Observe(new("tie-b", 60, "Alpha", ["clerk"], Site: "plaza", Kind: "note", Subject: "tie-subj"));
        s.Observe(new("tie-a", 60, "Beta", ["clerk"], Site: "plaza", Kind: "note", Subject: "tie-subj"));
        s.Observe(new("tie-c", 60, "Gamma", ["clerk"], Site: "plaza", Kind: "note", Subject: "tie-subj"));
        var tieAsc = s.SearchContext(new("clerk", "ties", 60, Subject: "tie-subj", Limit: 5) { Order = "oldest" });
        var tieDesc = s.SearchContext(new("clerk", "ties", 60, Subject: "tie-subj", Limit: 5) { Order = "newest" });
        Require(tieAsc.Hits.Select(h => h.Evidence.Id).SequenceEqual(["tie-a", "tie-b", "tie-c"]) &&
                tieDesc.Hits.Select(h => h.Evidence.Id).SequenceEqual(["tie-a", "tie-b", "tie-c"]),
            "Same-tick tie-break by ordinal ID failed.");

        // Cross-domain cards + DiscloseTo privacy gating under both newest and oldest
        s.Learn(new("pub-1", "lore", "canon", "archive", 5, "First public chronicle.", ["clerk"]));
        s.Learn(new("priv-secret", "intelligence", "reported", "scout", 50, "Restricted courier route.", ["clerk"], DiscloseTo: ["alice"]));
        s.Learn(new("pub-2", "lore", "canon", "archive", 55, "Final public decree.", ["clerk"]));

        var privForBob = s.SearchContext(new("clerk", "route", 60, ListenerId: "bob", Domain: "intelligence") { Order = "newest" });
        var privForGroup = s.SearchContext(new("clerk", "route", 60, ListenerId: "alice", Domain: "intelligence")
        {
            Order = "oldest",
            AdditionalListeners = ["bob"]
        });
        var privNoListener = s.SearchContext(new("clerk", "route", 60, Domain: "intelligence") { Order = "newest" });
        var privForAlice = s.SearchContext(new("clerk", "route", 60, ListenerId: "alice", Domain: "intelligence") { Order = "newest" });
        Require(privForBob.Hits.Length == 0 && privForGroup.Hits.Length == 0 && privNoListener.Hits.Length == 0 &&
                privForAlice.Hits.Select(h => h.Evidence.Id).SequenceEqual(["priv-secret"]),
            "DiscloseTo privacy violated under ordered searchContext.");

        // CompileContext and BeginContext (local exact-or-empty fast path) preserve order and anchors
        var compiled = s.CompileContext(new("clerk", "chronicle", 55, Domain: "lore", Limit: 2,
            Anchors: [new("memory", "obs-01")]) { Order = "oldest" });
        Require(compiled.Method == "oldest" && compiled.Evidence.Select(e => e.Id).SequenceEqual(["obs-01", "pub-1", "pub-2"]),
            "CompileContext with Order='oldest' and anchor failed.");

        var ticket = s.BeginContext(new(new("clerk", "chronicle", 55, Subject: "hero", Limit: 3) { Order = "oldest" }, "openrouter"));
        Require(SpinWait.SpinUntil(() => s.ContextStatus(ticket).State == "ready", TimeSpan.FromSeconds(30)),
            "BeginContext with Order='oldest' did not complete promptly.");
        var job = s.ContextStatus(ticket);
        Require(job.Detail == "exact-or-empty" && job.Packet!.Method == "oldest" &&
                job.Packet.Evidence.Select(e => e.Tick).SequenceEqual([1L, 2L, 3L]),
            "BeginContext with Order='oldest' did not use local chronological path.");

        // Unordered default behavior unchanged
        s.Learn(new("match-kw", "report", "canon", "archive", 12, "Specific obsidiancompass token reported here.", ["clerk"]));
        var defaultQuery = s.SearchContext(new("clerk", "obsidiancompass", 60, Limit: 3));
        Require(defaultQuery.Method == "lexical" && defaultQuery.Hits.Select(h => h.Evidence.Id).SequenceEqual(["match-kw"]),
            "Default unordered searchContext behavior changed.");

        // Cross-domain same-tick same-ID tie breaks strictly by ordinal Domain
        s.Observe(new("same-id", 61, "Memory record.", ["clerk"], Kind: "note", Subject: "cross-tie"));
        s.Learn(new("same-id", "lore", "canon", "archive", 61, "Lore record.", ["clerk"]));
        var crossTieAsc = s.SearchContext(new("clerk", "same-id", 61, RecordId: "same-id", Limit: 5) { Order = "oldest" });
        var crossTieDesc = s.SearchContext(new("clerk", "same-id", 61, RecordId: "same-id", Limit: 5) { Order = "newest" });
        Require(crossTieAsc.Hits.Select(h => h.Evidence.Domain).SequenceEqual(["lore", "memory"]) &&
                crossTieDesc.Hits.Select(h => h.Evidence.Domain).SequenceEqual(["lore", "memory"]),
            "Cross-domain same-tick same-ID tie-break by ordinal Domain failed.");

        // UntilTick expiry respected under ordered search
        s.Learn(new("exp-card", "lore", "canon", "archive", 56, "Short-lived notice.", ["clerk"], UntilTick: 58));
        var beforeExpiry = s.SearchContext(new("clerk", "notice", 57, Domain: "lore", Limit: 3) { Order = "newest" });
        var atExpiry = s.SearchContext(new("clerk", "notice", 58, Domain: "lore", Limit: 3) { Order = "newest" });
        Require(beforeExpiry.Hits.Any(h => h.Evidence.Id == "exp-card") &&
                atExpiry.Hits.All(h => h.Evidence.Id != "exp-card"),
            "UntilTick expiry failed under ordered searchContext.");

        // LinkDepth > 0 expands linked records from chronological seeds
        s.Learn(new("link-target", "lore", "canon", "archive", 2, "Linked reference card.", ["clerk"]));
        s.Learn(new("link-root", "lore", "canon", "archive", 59, "Latest root card.", ["clerk"])
        {
            Links = [new("lore", "link-target")]
        });
        var linkedOrdered = s.SearchContext(new("clerk", "linked", 60, Domain: "lore", Limit: 2)
        {
            LinkDepth = 1,
            Order = "newest"
        });
        Require(linkedOrdered.Method == "newest" &&
                linkedOrdered.Hits.Select(h => h.Evidence.Id).SequenceEqual(["link-root", "link-target"]) &&
                linkedOrdered.Hits[1].Via == new ContextRef("lore", "link-root"),
            "LinkDepth > 0 expansion failed under Order='newest'.");

        // TurnContext temporary facts included when ordered
        var turnScope = s.TurnContextStatus(new("clerk", "alice"));
        Require(s.ReplaceTurnContext(new(turnScope.SessionId, "clerk", "alice", turnScope.Revision + 1, 62,
            [new("turn-now", "Live temporary note.", "alice")])),
            "ReplaceTurnContext failed.");
        var turnOrdered = s.SearchContext(new("clerk", "temporary", 62, ListenerId: "alice", Domain: "turn", Limit: 3) { Order = "newest" });
        Require(turnOrdered.Method == "newest" &&
                turnOrdered.Hits.Select(h => h.Evidence.Id).SequenceEqual(["turn-now"]),
            "TurnContext temporary fact missing under ordered searchContext.");

        // PrepareReply + ResolveReply with Order and unseen identifier token in Question preserve chronological accounts
        var replyPrompt = s.PrepareReply(new(new("clerk", "summary for UNSEEN-99", 50, Subject: "hero", Limit: 3) { Order = "newest" }));
        Require(replyPrompt.Method == "newest" && replyPrompt.Options.Length == 3 &&
                replyPrompt.Options.Select(o => o.Account.Tick).SequenceEqual([40L, 39L, 38L]),
            "PrepareReply dropped chronological options with identifier token in question.");
        var resolved = s.ResolveReply(new(replyPrompt.Turn, "{\"choice\":1}"));
        Require(resolved.Status == "account" && resolved.Citation?.Id == "obs-40",
            "ResolveReply dropped chronological account with unseen identifier in question.");

        // Invalid order strings & EpisodeId combination rejected explicitly by name
        foreach (string bad in new[] { "chronological", "", "NEWEST" })
            Reject<ArgumentException>(() => s.SearchContext(new("clerk", "q", 60) { Order = bad }), $"Unknown context order '{bad}'");
        Reject<ArgumentException>(() => s.SearchContext(new("clerk", "q", 60) { EpisodeId = "obs-01", Order = "newest" }),
            "Episode recall uses a single event root");
    }

    private static void CheckRecallFiltersAndPersistence(string root)
    {
        static void Populate335(EngineSession s)
        {
            s.RegisterActor("keeper");
            s.RegisterActor("neighbor");

            // Tick 1: earliest player greeting (must survive >256 routine observations when filtered)
            s.Observe(new("greet-00", 1, "First greeting at dawn.", ["keeper"], Site: "gate", Kind: "greeting", Subject: "player"));

            for (int i = 1; i <= 300; i++)
            {
                s.Observe(new($"routine-{i:D3}", 1 + i, $"Routine chore {i}.", ["keeper"], Site: "yard", Kind: "routine", Subject: "weather"));
                if (i % 21 == 0 && i / 21 <= 14)
                {
                    int gi = i / 21;
                    s.Observe(new($"greet-{gi:D2}", 1 + i, $"Greeting #{gi}.", ["keeper"], Site: "gate", Kind: "greeting", Subject: "player"));
                }
                if (i % 15 == 0)
                {
                    int ti = i / 15;
                    s.Observe(new($"trade-{ti:D2}", 1 + i, $"Trade #{ti}.", ["keeper"], Site: "market", Kind: "trade", Subject: "player"));
                }
            }
            s.Observe(new("other-player-greet", 400, "Neighbor greeted player.", ["neighbor"], Site: "gate", Kind: "greeting", Subject: "player"));
        }

        foreach (var (tag, enc, compaction) in new (string, string?, CompactionPolicy?)[]
        {
            ("plain", null, null),
            ("br1", "br1", null),
            ("br2-retain400", "br2", new CompactionPolicy(RetainObservations: 400))
        })
        {
            string slot = Path.Combine(root, $"recall-filter-{tag}.sim");
            var mf = new HostManifest(1, $"w-recall-{tag}", ["actorIds", "witnesses"], ["memory", "retrieval"])
            {
                CheckpointEncoding = enc,
                Compaction = compaction
            };

            using (var s = EngineSession.Connect(mf, slot))
            {
                Populate335(s);

                // Default unfiltered recall (limit 256) excludes tick 1 due to >300 newer routine events
                var unfiltered = s.Recall("keeper", 256);
                Require(unfiltered.Length == 256 && unfiltered.All(r => r.EventId != "greet-00"),
                    "Unfiltered Recall(256) did not keep newest-256 behavior.");

                // Subject filter returns newest matching entries in receipt order
                var bySubject = s.Recall("keeper", 16, subject: "player");
                Require(bySubject.Length == 16 &&
                        bySubject[0].Tick < bySubject[^1].Tick &&
                        bySubject.All(r => r.Subject == "player"),
                    "Recall subject filter failed.");

                // Subject + Kind returns all 15 player greetings including tick 1 in chronological order
                var greetings = s.Recall("keeper", 20, subject: "player", kind: "greeting");
                Require(greetings.Length == 15 &&
                        greetings[0].EventId == "greet-00" && greetings[0].Tick == 1 &&
                        greetings[^1].EventId == "greet-14",
                    "Recall subject+kind filter dropped tick-1 memory or broke order.");

                // Kind-only returns 5 newest trades in receipt order
                var trades = s.Recall("keeper", 5, kind: "trade");
                Require(trades.Select(r => r.EventId).SequenceEqual(["trade-16", "trade-17", "trade-18", "trade-19", "trade-20"]),
                    "Recall kind-only filter failed.");

                // Unknown/non-matching returns empty; neighbor stays isolated; blank filter IDs throw ArgumentException
                Require(s.Recall("keeper", 16, subject: "nobody").Length == 0, "Expected empty recall for unmatched subject.");
                Require(s.Recall("neighbor", 16, subject: "player").Select(r => r.EventId).SequenceEqual(["other-player-greet"]),
                    "Neighbor filtered recall leaked keeper entries.");
                Reject<ArgumentException>(() => s.Recall("keeper", 16, subject: "   "));
                Reject<ArgumentException>(() => s.Recall("keeper", 16, kind: ""));

                s.Save();
            }

            using (var re = EngineSession.Connect(mf, slot))
            {
                var reGreetings = re.Recall("keeper", 20, subject: "player", kind: "greeting");
                var reTrades = re.Recall("keeper", 5, kind: "trade");
                Require(reGreetings.Length == 15 && reGreetings[0].EventId == "greet-00" && reGreetings[^1].EventId == "greet-14" &&
                        reTrades.Select(r => r.EventId).SequenceEqual(["trade-16", "trade-17", "trade-18", "trade-19", "trade-20"]),
                    $"Filtered recall failed save/reopen parity ({tag}).");
            }
        }

        // Default br2 Compaction (RetainObservations: 64 per actor) keeps newest 64 keeper events across Save/reopen
        string compactedSlot = Path.Combine(root, "recall-filter-br2-default.sim");
        var compactedMf = new HostManifest(1, "w-recall-br2-default", ["actorIds", "witnesses"], ["memory", "retrieval"])
        {
            CheckpointEncoding = "br2"
        };
        using (var s = EngineSession.Connect(compactedMf, compactedSlot))
        {
            Populate335(s);
            Require(s.Recall("keeper", 20, subject: "player", kind: "greeting").Length == 15 &&
                    s.Recall("keeper", 5, kind: "trade").Select(r => r.EventId).SequenceEqual(["trade-16", "trade-17", "trade-18", "trade-19", "trade-20"]),
                "Pre-compaction br2 filtered recall mismatch.");
            s.Save();
        }
        using (var re = EngineSession.Connect(compactedMf, compactedSlot))
        {
            var survivingGreetings = re.Recall("keeper", 20, subject: "player", kind: "greeting");
            var survivingTrades = re.Recall("keeper", 5, kind: "trade");
            var survivingNeighbor = re.Recall("neighbor", 16, subject: "player");
            Require(survivingGreetings.Select(r => r.EventId).SequenceEqual(["greet-12", "greet-13", "greet-14"]) &&
                    survivingTrades.Select(r => r.EventId).SequenceEqual(["trade-17", "trade-18", "trade-19", "trade-20"]) &&
                    survivingNeighbor.Select(r => r.EventId).SequenceEqual(["other-player-greet"]),
                "Default br2 RetainObservations=64 compacted filtered recall mismatch.");
        }
    }
}
