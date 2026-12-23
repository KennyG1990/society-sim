#nullable enable
using System.Diagnostics;
using SocietySim.Hosting;

internal static class SocialDisplayNamesAndTextContract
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
        CheckCapabilities();
        CheckRenameLeavesRevisionAndHelpContactIntact(root);
        CheckAttributionGuardsAndRenames(root);
        CheckTextValidationPropagationAndNetwork(root);
        CheckAlreadyObservedBehaviorAndRecall(root);
        CheckTellRefusalsAndTellableScaling(root);
        CheckDecisionPacketAndForkIsolation(root);
        CheckByteIdenticalSavesWhenUnused(root);
        Console.WriteLine("PASS: #372 Part 2 display names, social text, alreadyObserved, attribution guards, tellable O(N), and byte-identical saves.");
    }

    private static void CheckCapabilities()
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps["displayName"].Module == "identity" && caps["displayName"].Version == 1, "Missing displayName capability v1.");
        Require(caps["socialText"].Module == "social" && caps["socialText"].Version == 1, "Missing socialText capability v1.");
        var ok = ModuleCatalog.Check(new(1, "w-caps", ["actorIds"], ["identity", "social"])
        {
            RequiresCapabilities = new Dictionary<string, int> { ["displayName"] = 1, ["socialText"] = 1 }
        });
        Require(ok.Ready, "Manifest requiring displayName and socialText should be ready.");
    }

    private static void CheckRenameLeavesRevisionAndHelpContactIntact(string root)
    {
        foreach (string? enc in new string?[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"rename-help-{tag}.sim");
            var mf = new HostManifest(1, $"w-rename-{tag}", ["actorIds", "opportunities", "actionOutcomes"],
                ["identity", "behavior", "social"])
            { CheckpointEncoding = enc };

            using (var s = EngineSession.Connect(mf, slot))
            {
                Require(s.BindActor(new("h-seeker", "seeker", "person", Capabilities: ["witness"])
                { DisplayName = "Seeker" }), "Bind seeker failed.");
                Require(s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"])
                { DisplayName = "Helper One" }), "Bind helper failed.");

                s.DefineNeed(new("rest", 100, 1));
                s.DefineResource(new("bed", 2));
                s.DefineAction(new("sleep", 1, "bed", 1, 2, [new("rest", 50)]));
                s.SetupAutonomy(new([new("camp", [], ["b1"])], Execution: "host"));
                s.AddNeed(new("seeker", "rest", 5));
                s.EnrollActor(new("seeker", "camp"));

                // Bind active HelpPolicy pinned to helper's IdentityRevision == 1
                s.SetHelpPolicy(new("seeker", 1, 0, 50, "rest", 20, 1, "camp-rest",
                    [new("helper", "camp-rest", true) { IdentityRevision = 1 }]));
                s.ReportReach(new($"w-rename-{tag}", "seeker", "helper", IdentityRevision: 1, Revision: 1,
                    Tick: 0, Until: 20, SiteId: "camp", Outcome: "camp-rest", Available: true, Permitted: true));

                // Display-name-only rename keeps Revision == 1 and leaves HelpPolicy contact working
                Require(s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Chief Helper" }), "Rename helper failed.");
                var resolved = s.ResolveActor(new(ActorId: "helper"));
                Require(resolved != null && resolved.Revision == 1 && resolved.DisplayName == "Chief Helper",
                    "Display-name rename should preserve Revision == 1.");

                // Replay of identical rename returns applied: false
                Require(!s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Chief Helper" }), "Identical rename replay must return false.");

                // Invalid display names rejected cleanly
                Reject<ArgumentException>(() => s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Line1\nLine2" }), "displayName");
                Reject<ArgumentException>(() => s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Line1\u2028Line2" }), "displayName");
                Reject<ArgumentException>(() => s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "   " }), "displayName");
                Reject<ArgumentException>(() => s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = new string('x', 257) }), "displayName");

                // 256 chars accepted
                Require(s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = new string('n', 256) }), "256-char display name should be accepted.");
                // Rename back cleanly to "Renamed Helper" before saving
                Require(s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Renamed Helper" }), "Rename helper back failed.");

                s.AdvanceAutonomy(new(2, 20, 1));
                var intent = s.ReadHelpIntent(new("seeker"));
                Require(intent != null && intent.Recipient == "helper" && intent.Outcome == "camp-rest",
                    $"Help contact pinned to IdentityRevision=1 failed after pure DisplayName rename ({tag}).");
                Require(s.RespondHelp(new("seeker", intent!.EpisodeId, intent.Revision, "helper", 2, "delivered")),
                    $"Help delivery failed after pure DisplayName rename ({tag}).");
                s.Save();
            }

            using (var re = EngineSession.Connect(mf, slot))
            {
                var helper = re.ResolveActor(new(ActorId: "helper"));
                Require(helper != null && helper.Revision == 1 && helper.DisplayName == "Renamed Helper",
                    $"Saved DisplayName/Revision did not survive reopen ({tag}).");
                // Structural role change still bumps Revision to 2
                Require(re.BindActor(new("h-helper", "helper", "person", Roles: ["leader"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Renamed Helper" }), "Role change failed.");
                Require(re.ResolveActor(new(ActorId: "helper"))?.Revision == 2, "Structural update must increment Revision.");
            }
        }

        // Tampered displayName in saved snapshot throws InvalidDataException cleanly
        string badSlot = Path.Combine(root, "rename-tampered.sim");
        var badMf = new HostManifest(1, "w-rename-tamper", ["actorIds"], ["identity"]);
        using (var s = EngineSession.Connect(badMf, badSlot))
        {
            s.BindActor(new("h-a", "a", "person") { DisplayName = "Ada" });
            s.Save();
        }
        SaveEdits.Refuse(badMf, badSlot, "saved actor identity", doc =>
        {
            foreach (var actor in doc["identities"]!.AsArray())
                actor!["displayName"] = "Bad\nName";
        });
    }

    private static void CheckAttributionGuardsAndRenames(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"attrib-{tag}.sim");
            var mf = new HostManifest(1, $"w-attrib-{tag}", ["actorIds", "witnesses"],
                ["identity", "memory", "retrieval", "social"])
            { CheckpointEncoding = enc };

            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("h-listener", "listener", "person", Capabilities: ["witness"]));
                s.BindActor(new("h-visitor", "visitor", "person", Capabilities: ["witness"]));
                s.BindActor(new("h-ada", "actor-ada", "person", Capabilities: ["witness"]) { DisplayName = "Ada" });
                s.BindActor(new("h-bob", "bob", "person", Capabilities: ["witness"]) { DisplayName = "Guard" });
                s.BindActor(new("h-carl", "carl", "person", Capabilities: ["witness"]) { DisplayName = "Guard" });
                s.BindActor(new("h-dan", "dan", "person", Capabilities: ["witness"]) { DisplayName = "visitor" }); // Collides with another actor's ID case-insensitively
                s.BindActor(new("h-self", "selfname", "person", Capabilities: ["witness"]) { DisplayName = "SelfName" }); // Matches only own ID -> allowed

                s.RecordSocial(new("s-ada", 1, "actor-ada", "see", Subject: "mill", Predicate: "wheel", Value: "fixed", Until: 30)
                { Text = "The mill wheel turns cleanly." });
                s.RecordSocial(new("t-ada", 1, "actor-ada", "tell", Other: "listener", Reference: "s-ada"));

                s.RecordSocial(new("s-bob", 1, "bob", "see", Subject: "gate", Predicate: "state", Value: "north-shut", Until: 30)
                { Text = "North gate is bolted." });
                s.RecordSocial(new("t-bob", 1, "bob", "tell", Other: "listener", Reference: "s-bob"));

                s.RecordSocial(new("s-carl", 1, "carl", "see", Subject: "gate", Predicate: "state", Value: "north-open", Until: 30)
                { Text = "North gate stands wide open." });
                s.RecordSocial(new("t-carl", 1, "carl", "tell", Other: "listener", Reference: "s-carl"));

                s.RecordSocial(new("s-dan", 1, "dan", "see", Subject: "dam", Predicate: "level", Value: "high", Until: 30)
                { Text = "River dam level is high." });
                s.RecordSocial(new("t-dan", 1, "dan", "tell", Other: "listener", Reference: "s-dan"));

                s.RecordSocial(new("s-self", 1, "selfname", "see", Subject: "pier", Predicate: "deck", Value: "dry", Until: 30)
                { Text = "Pier deck is dry." });
                s.RecordSocial(new("t-self", 1, "selfname", "tell", Other: "listener", Reference: "s-self"));

                // SearchContext indexes SourceName cleanly even when text uses different terms
                var byName = s.SearchContext(new("listener", "Ada wheel", 1, ListenerId: "visitor"));
                Require(byName.Hits.Any(h => h.Evidence.Source == "actor-ada" && h.Evidence.SourceName == "Ada" &&
                        h.Evidence.Text == "Ada told me The mill wheel turns cleanly."),
                    "Search by DisplayName failed to find Ada's report.");

                // Case A: Unique unambiguous DisplayName works in account, spoken, and sourced modes
                var uniqSourced = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var uniqRes = s.ResolveReply(new(uniqSourced.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(uniqRes.Text == "Ada told me The mill wheel turns cleanly.",
                    $"Unique DisplayName sourced reply mismatch: {uniqRes.Text}");

                var uniqSpoken = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                var uniqPending = s.ResolveReply(new(uniqSpoken.Turn, """{"choice":1,"line":"Ada told me the wheel turns cleanly."}"""));
                Require(uniqPending.Status == "needs-review", "Valid DisplayName attribution should reach review.");
                var uniqConf = s.ConfirmReply(new(uniqSpoken.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(uniqConf.Text == "Ada told me the wheel turns cleanly.",
                    $"Unique DisplayName spoken confirm failed: {uniqConf.Text}");

                // Case B (Failure test #3): Two sources with same DisplayName "Guard" in one packet -> rejected in favor of ActorId
                var dupTurn = s.PrepareReply(new(new("listener", "gate bolted open", 1, ListenerId: "visitor"), Presentation: "sourced"));
                Require(dupTurn.Options.Length == 2 && dupTurn.Options.All(o => o.Account.SourceName == "Guard"),
                    "Expected two Guard reports in duplicate-name packet.");
                var dupPending = s.ResolveReply(new(dupTurn.Turn, """{"outcome":"accounts","choices":[1,2]}"""));
                var dupConf = s.ConfirmReply(new(dupTurn.Turn, """{"choices":[1,2],"disagree":true,"direct":false}"""));
                Require(dupConf.Text.Contains("My source was bob:", StringComparison.Ordinal) &&
                        dupConf.Text.Contains("My source was carl:", StringComparison.Ordinal),
                    $"Duplicate DisplayName 'Guard' must fall back to actorIds bob/carl, got: {dupConf.Text}");

                var dupSpoken = s.PrepareReply(new(new("listener", "gate bolted open", 1, ListenerId: "visitor"), Presentation: "spoken"));
                int guardChoice = Array.FindIndex(dupSpoken.Options, o => o.Account.Source == "bob") + 1;
                var dupSpokenPending = s.ResolveReply(new(dupSpoken.Turn, $"{{\"choice\":{guardChoice},\"line\":\"Guard told me the north gate is bolted.\"}}"));
                Require(dupSpokenPending.Status == "needs-review",
                    $"Expected pending-support review in spoken mode, got {dupSpokenPending.Status}/{dupSpokenPending.Reason}");
                var dupSpokenConf = s.ConfirmReply(new(dupSpoken.Turn, """{"supported":true,"quote":"North gate is bolted."}"""));
                Require(dupSpokenConf.Reason == "selected-account" && dupSpokenConf.Text.StartsWith("My source was bob:", StringComparison.Ordinal),
                    $"Duplicate DisplayName prose in spoken mode must not be trusted without actorId: {dupSpokenConf.Text}");

                // Case C (Failure test #4): DisplayName colliding with another actor's ID ("visitor") is refused; ActorId works
                var idCollideSourced = s.PrepareReply(new(new("listener", "dam level", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var idCollideRes = s.ResolveReply(new(idCollideSourced.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(idCollideRes.Text.StartsWith("My source was dan:", StringComparison.Ordinal),
                    $"Colliding DisplayName must fall back to actorId 'dan': {idCollideRes.Text}");

                var idCollideSpoken = s.PrepareReply(new(new("listener", "dam level", 1, ListenerId: "visitor"), Presentation: "spoken"));
                var idCollidePending = s.ResolveReply(new(idCollideSpoken.Turn, """{"choice":1,"line":"visitor told me river dam is high."}"""));
                Require(idCollidePending.Status == "needs-review",
                    $"Expected pending-support review in spoken mode, got {idCollidePending.Status}/{idCollidePending.Reason}");
                var idCollideConf = s.ConfirmReply(new(idCollideSpoken.Turn, """{"supported":true,"quote":"River dam level is high."}"""));
                Require(idCollideConf.Reason == "selected-account" && idCollideConf.Text.StartsWith("My source was dan:", StringComparison.Ordinal),
                    $"Colliding DisplayName spoken prose must fall back to 'dan': {idCollideConf.Text}");

                // Case C2: SelfName matching only its own ActorId works cleanly
                var selfTurn = s.PrepareReply(new(new("listener", "pier deck", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var selfRes = s.ResolveReply(new(selfTurn.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(selfRes.Text == "SelfName told me Pier deck is dry.", $"Own-ID case-variant DisplayName should be accepted: {selfRes.Text}");

                // Case D (Failure test #2): Rename between PrepareReply and ResolveReply / ConfirmReply
                var renameBeforeResolveSourced = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var renameBeforeResolveSpoken = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                var renameBeforeConfirmSpoken = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                // Advance ResolveReply on renameBeforeConfirmSpoken WHILE DisplayName is still "Ada", then rename before ConfirmReply!
                var pendingWhileAda = s.ResolveReply(new(renameBeforeConfirmSpoken.Turn, """{"choice":1,"line":"Ada told me wheel works."}"""));
                Require(pendingWhileAda.Status == "needs-review", "Expected pending review before rename.");

                Require(s.BindActor(new("h-ada", "actor-ada", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Clara" }),
                    "Rename Ada->Clara failed.");

                var afterRenameSourced = s.ResolveReply(new(renameBeforeResolveSourced.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(afterRenameSourced.Text.StartsWith("My source was actor-ada:", StringComparison.Ordinal),
                    $"Renamed speaker in sourced ResolveReply must fall back to 'actor-ada': {afterRenameSourced.Text}");

                s.ResolveReply(new(renameBeforeResolveSpoken.Turn, """{"choice":1,"line":"Ada told me the wheel turns."}"""));
                var afterRenameSpoken = s.ConfirmReply(new(renameBeforeResolveSpoken.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(afterRenameSpoken.Text.StartsWith("My source was actor-ada:", StringComparison.Ordinal),
                    $"Renamed speaker in spoken ResolveReply must fall back to 'actor-ada': {afterRenameSpoken.Text}");

                var afterRenameMidReview = s.ConfirmReply(new(renameBeforeConfirmSpoken.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(afterRenameMidReview.Reason == "review-selected-account" &&
                        afterRenameMidReview.Text.StartsWith("My source was actor-ada:", StringComparison.Ordinal),
                    $"Renamed speaker between ResolveReply and ConfirmReply must fall back to 'actor-ada': {afterRenameMidReview.Text}");

                // ActorId always works even after rename
                var renameUsesIdSpoken = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                s.ResolveReply(new(renameUsesIdSpoken.Turn, """{"choice":1,"line":"Clara (actor-ada) told me wheel turns."}"""));
                var okWithId = s.ConfirmReply(new(renameUsesIdSpoken.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(okWithId.Text == "Clara (actor-ada) told me wheel turns.", "Authoritative actorId must always pass attribution.");

                s.Save();
            }

            // Reopen after save sees updated DisplayName "Clara" and no stale "Ada"
            using (var re = EngineSession.Connect(mf, slot))
            {
                var turn = re.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "sourced"));
                Require(turn.Options[0].Account.SourceName == "Clara" && turn.Options[0].Account.Text.StartsWith("Clara told me ", StringComparison.Ordinal),
                    $"Post-reopen DisplayName mismatch ({tag}).");
                var res = re.ResolveReply(new(turn.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(res.Text == "Clara told me The mill wheel turns cleanly.", $"Post-reopen sourced reply mismatch ({tag}).");
            }
        }
    }

    private static void CheckTextValidationPropagationAndNetwork(string root)
    {
        string slot = Path.Combine(root, "social-text.sim");
        var mf = new HostManifest(1, "w-social-text", ["actorIds", "witnesses"],
            ["identity", "memory", "retrieval", "social", "network"]);

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("h-a", "a", "person", Capabilities: ["witness"]) { DisplayName = "Ari" });
            s.BindActor(new("h-b", "b", "person", Capabilities: ["witness"]) { DisplayName = "Bryn" });
            s.BindActor(new("h-c", "c", "person", Capabilities: ["witness"]) { DisplayName = "Corin" });
            s.BindActor(new("h-liar", "liar", "person", Capabilities: ["witness"]) { DisplayName = "Liar" });

            // Text validation rejections
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-nl", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear")
            { Text = "Line 1\nLine 2" }), "text");
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-ls", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear")
            { Text = "Line 1\u2029Line 2" }), "text");
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-ctrl", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear")
            { Text = "Bad\ttab" }), "text");
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-len", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear")
            { Text = new string('t', 513) }), "text");
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-kind", 0, "a", "talk", Value: "on")
            { Text = "Unsupported text kind" }));

            // True observation with 512-char boundary text + 2-hop relay + DisplayNames
            string edgeText = "courieredge " + new string('a', 500);
            s.RecordSocial(new("see-edge", 0, "a", "see", Subject: "ridge", Predicate: "path", Value: "clear", Until: 30) { Text = edgeText });
            s.RecordSocial(new("see-story", 1, "a", "see", Subject: "bridge", Predicate: "state", Value: "out", Until: 30)
            { Text = "The west bridge washed out at dawn." });
            s.RecordSocial(new("tell-ab", 1, "a", "tell", Other: "b", Reference: "see-story"));
            s.RecordSocial(new("tell-bc", 1, "b", "tell", Other: "c", Reference: "see-story"));

            var aCtx = s.SearchContext(new("a", "bridge washed out", 1, Domain: "intelligence"));
            Require(aCtx.Hits.Any(h => h.Evidence.Basis == "witnessed" && h.Evidence.SourceName == null &&
                    h.Evidence.Text == "The west bridge washed out at dawn."),
                "Firsthand witnessed text must keep SourceName null.");

            var bCtx = s.SearchContext(new("b", "bridge washed out", 1, Domain: "intelligence"));
            Require(bCtx.Hits.Any(h => h.Evidence.Text == "Ari told me The west bridge washed out at dawn."),
                "1-hop text + DisplayName formatting mismatch.");

            var cCtx = s.SearchContext(new("c", "bridge washed out", 1, Domain: "intelligence"));
            Require(cCtx.Hits.Any(h => h.Evidence.Text == "Bryn told me (via 2 hops from Ari) The west bridge washed out at dawn."),
                "2-hop text + DisplayName formatting mismatch.");

            // Custom Text on explicit lie (and null on spontaneous lie)
            s.RecordSocial(new("pers-liar", 1, "liar", "personality")
            {
                Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10)
            });
            s.RecordSocial(new("lie-custom", 1, "liar", "lie", Other: "b", Subject: "bridge", Predicate: "state", Value: "intact", Until: 30)
            { Text = "The bridge timbers are freshly tarred." });
            var lieCtx = s.SearchContext(new("liar", "freshly tarred", 1, ListenerId: "b", Domain: "intelligence"));
            Require(lieCtx.Hits.Any(h => h.Evidence.Basis == "deception" &&
                    h.Evidence.SourceName == "Liar" &&
                    h.Evidence.Text == "The bridge timbers are freshly tarred."),
                "VisibleDeceptions failed to project custom lie text and SourceName.");

            // SettlementNetwork delayed courier preserves Text across sites
            s.DefineSettlement(new("def-west", 1, "west"));
            s.DefineSettlement(new("def-east", 1, "east"));
            s.DefineRoute(new("def-route", 1, "road", "west", "east", 2, 2));
            s.SendDelayedMessage(new("courier-msg", 1, "a", "c", "west", "east", RouteId: "road", SourceEventId: "see-edge"));
            s.DeliverDelayedMessages(new("deliver-ok", 3));
            var cCourier = s.SearchContext(new("c", "courieredge", 3, Domain: "intelligence"));
            Require(cCourier.Hits.Any(h => h.Evidence.Text == $"Ari told me {edgeText}"),
                "Courier delivery failed to preserve 512-char custom Text.");

            s.Save();
        }

        // Tampered checkpoint Text on SocialEvent rejected cleanly
        SaveEdits.Refuse(mf, slot, "social history", doc =>
        {
            foreach (var ev in doc["social"]!["events"]!.AsArray())
                if ((string?)ev!["eventId"] == "see-story")
                    ev["text"] = "Bad\nMultiline";
        });
    }

    private static void CheckAlreadyObservedBehaviorAndRecall(string root)
    {
        string slot = Path.Combine(root, "already-observed.sim");
        var mf = new HostManifest(1, "w-already-obs", ["actorIds", "witnesses"],
            ["identity", "memory", "retrieval", "social"])
        {
            CheckpointEncoding = "br2",
            Compaction = new(RetainObservations: 1, RetainTransfers: 1, RetainUses: 1)
        };

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("h-w", "w", "person", Capabilities: ["witness"]) { DisplayName = "Witness" });
            s.BindActor(new("h-l", "l", "person", Capabilities: ["witness"]) { DisplayName = "Listener" });

            // AlreadyObserved allowed ONLY on see
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-ao-talk", 0, "w", "talk", Value: "on") { AlreadyObserved = true }));
            s.RecordSocial(new("s-ref", 0, "w", "see", Subject: "granary", Predicate: "stock", Value: "full", Until: 30));
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-ao-tell", 0, "w", "tell", Other: "l", Reference: "s-ref") { AlreadyObserved = true }));

            // Witness records observation in memory + deduplicated see in social
            s.Observe(new("mem-1", 1, "The granary is half full.", ["w"], Site: "granary", Kind: "audit", Subject: "granary"));
            s.RecordSocial(new("soc-1", 1, "w", "see", Subject: "granary", Predicate: "store", Value: "half", Until: 40)
            { Text = "The granary holds half stock.", AlreadyObserved = true });

            // Witness does NOT get duplicate intelligence entry (only the memory observation), yet Beliefs and socialTellable include soc-1!
            var wSearch = s.SearchContext(new("w", "granary", 1));
            Require(wSearch.Hits.All(h => !(h.Evidence.Domain == "intelligence" && h.Evidence.OriginId == "soc-1")),
                "AlreadyObserved=true must suppress hops==0 projection from witness's Social.Visible.");
            Require(s.ReadSocial(new("w", Subject: "granary")).Beliefs.Any(b => b.Predicate == "store" && b.Value == "half"),
                "AlreadyObserved=true must still update witness Beliefs.");
            var tellable = s.ReadTellable(new("w", "l"));
            Require(tellable.Reports.Any(r => r.Origin == "soc-1"),
                "AlreadyObserved=true report must still appear in socialTellable.");

            // Tell clears AlreadyObserved so listener sees it in intelligence, then fill memory so br2 folds mem-1
            Require(s.RecordSocial(new("tell-soc-1", 2, "w", "tell", Other: "l", Reference: "soc-1")),
                "Tell of AlreadyObserved report failed.");
            var lSearch = s.SearchContext(new("l", "granary", 2, Domain: "intelligence"));
            Require(lSearch.Hits.Any(h => h.Evidence.OriginId == "soc-1" &&
                    h.Evidence.Text == "Witness told me The granary holds half stock."),
                "Relayed AlreadyObserved report must be visible to listener.");

            // Newer memory pushes out mem-1 on br2 compaction; after reopen, witness cannot recall mem-1 yet can still tell soc-1 to m
            s.Observe(new("mem-2", 3, "Lantern oil was delivered.", ["w"], Site: "gate", Kind: "delivery", Subject: "oil"));
            s.BindActor(new("h-m", "m", "person", Capabilities: ["witness"]));
            s.Save();
        }

        using (var re = EngineSession.Connect(mf, slot))
        {
            // Recall shows mem-1 was folded by br2 RetainObservations=1
            Require(re.Recall("w", limit: 10).All(e => e.EventId != "mem-1"),
                "Setup: mem-1 should be folded under RetainObservations=1.");
            // Witness still has no direct intelligence recall of soc-1, yet can still tell it to m
            Require(re.SearchContext(new("w", "granary", 4)).Hits.All(h => h.Evidence.Id != "mem-1" && h.Evidence.OriginId != "soc-1"),
                "Witness should neither recall folded observation nor receive duplicate Social.Visible entry.");
            Require(re.RecordSocial(new("tell-after-fold", 4, "w", "tell", Other: "m", Reference: "soc-1")),
                "Witness must still be able to tell soc-1 after memory dropped mem-1.");
            Require(re.SearchContext(new("m", "granary", 4, Domain: "intelligence")).Hits.Any(h => h.Evidence.OriginId == "soc-1"),
                "Third actor m should receive relayed report.");
        }

        // Tampered checkpoint JSON with AlreadyObserved=true on tell must be rejected
        string badSlot = Path.Combine(root, "already-obs-tampered.sim");
        var badMf = new HostManifest(1, "w-ao-tamper", ["actorIds"], ["identity", "social"]);
        using (var s = EngineSession.Connect(badMf, badSlot))
        {
            s.BindActor(new("ha", "a", "person", Capabilities: ["witness"]));
            s.BindActor(new("hb", "b", "person", Capabilities: ["witness"]));
            s.RecordSocial(new("e1", 0, "a", "see", Subject: "s", Predicate: "p", Value: "v"));
            s.RecordSocial(new("e2", 0, "a", "tell", Other: "b", Reference: "e1"));
            s.Save();
        }
        SaveEdits.Refuse(badMf, badSlot, "social history", doc =>
        {
            foreach (var ev in doc["social"]!["events"]!.AsArray())
                if ((string?)ev!["eventId"] == "e2")
                    ev["alreadyObserved"] = true;
        });
    }

    private static void CheckTellRefusalsAndTellableScaling(string root)
    {
        string slot = Path.Combine(root, "tell-reasons-scale.sim");
        var mf = new HostManifest(1, "w-tell-scale", ["actorIds"], ["identity", "social"]);
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("ha", "a", "person", Capabilities: ["witness"]));
        s.BindActor(new("hb", "b", "person", Capabilities: ["witness"]));
        s.BindActor(new("hc", "c", "person", Capabilities: ["witness"]));

        s.RecordSocial(new("see-1", 0, "a", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 100));
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-self", 0, "a", "tell", Other: "a", Reference: "see-1")),
            "cannot tell a social report to themselves");

        s.RecordSocial(new("exit-c", 0, "c", "exit"));
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-to-gone", 0, "a", "tell", Other: "c", Reference: "see-1")),
            "Recipient has exited");
        s.RecordSocial(new("tell-ab", 0, "a", "tell", Other: "b", Reference: "see-1"));
        s.RecordSocial(new("exit-b", 0, "b", "exit"));
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-from-gone", 0, "b", "tell", Other: "a", Reference: "see-1")),
            "Speaker has exited");

        // O(N) scaling check on socialTellable with 2,500 reports + withdrawals (was quadratic on v6)
        s.BindActor(new("hs1", "s1", "person", Capabilities: ["witness"]));
        s.BindActor(new("hs2", "s2", "person", Capabilities: ["witness"]));
        for (int i = 0; i < 2500; i++)
        {
            string id = $"m-{i}";
            s.RecordSocial(new(id, 1, "s1", "see", Subject: $"sub-{i}", Predicate: "p", Value: "v", Until: 5000));
            if ((i & 1) == 0)
                s.RecordSocial(new($"wd-{i}", 1, "s1", "withdraw", Reference: id));
        }
        var sw = Stopwatch.StartNew();
        var view = s.ReadTellable(new("s1", "s2", Limit: 16));
        sw.Stop();
        Require(view.TotalEligible == 1250 && view.Reports.Length == 16,
            $"Expected 1250 eligible reports after withdrawals, got {view.TotalEligible}.");
        Require(sw.ElapsedMilliseconds < 2000,
            $"socialTellable over 2500 reports + 1250 withdrawals took {sw.ElapsedMilliseconds}ms (expected O(N) < 2000ms).");
    }

    private static void CheckDecisionPacketAndForkIsolation(string root)
    {
        var mf = new HostManifest(1, "w-pkt-fork", ["actorIds", "opportunities", "actionOutcomes", "witnesses"],
            ["identity", "memory", "retrieval", "social", "behavior", "deliberation"]);
        using var s = EngineSession.Connect(mf);
        s.BindActor(new("hl", "l", "person", Capabilities: ["witness"]));
        s.BindActor(new("hv", "v", "person", Capabilities: ["witness"]));
        s.BindActor(new("hs", "src", "person", Capabilities: ["witness"]) { DisplayName = "InitialName" });
        s.DefineNeed(new("rest", 100, 1));
        s.DefineResource(new("bench", 2));
        s.DefineAction(new("sit", 1, "bench", 1, 1, [new("rest", 20)]));
        s.SetupAutonomy(new([new("plaza", [], ["b1"])]));
        s.SupplyTarget(new("b1", "bench", 2, 1));
        s.AddNeed(new("l", "rest", 40));
        s.EnrollActor(new("l", "plaza"));
        s.AddNeed(new("src", "rest", 100));
        s.EnrollActor(new("src", "plaza"));

        s.RecordSocial(new("s-msg", 0, "src", "see", Subject: "bench", Predicate: "status", Value: "clear", Until: 20)
        { Text = "The plaza bench is dry." });
        s.RecordSocial(new("t-msg", 0, "src", "tell", Other: "l", Reference: "s-msg"));

        // PrepareDecision -> rename source DisplayName -> ResolveDecision detects stale EvidenceStamp via DisplayNameVersion
        var pkt = s.PrepareDecision(new("l", 0, MaxEvidence: 4) { Question = "bench dry", ListenerId = "v" });
        Require(pkt.LegalMoves.Length == 1, "Expected 1 legal move in DecisionPacket.");
        Require(pkt.VisibleEvidence.Any(e => e.SourceName == "InitialName" &&
                e.Text == "InitialName told me The plaza bench is dry."),
            "DecisionPacket missing DisplayName projection.");

        s.BindActor(new("hs", "src", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "UpdatedName" });
        Reject<InvalidOperationException>(() =>
            s.ResolveDecision(new(pkt.PacketId, """{"choice":1,"reason":"Rest"}""")), "Stale decision packet");

        // Fork isolation check
        using (var fork = s.Fork())
        {
            Require(fork.BindActor(new("hs", "src", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "ForkName" }),
                "Fork BindActor rename failed.");
            Require(fork.ResolveActor(new(ActorId: "src"))?.DisplayName == "ForkName",
                "Fork did not see renamed DisplayName.");
            Require(s.ResolveActor(new(ActorId: "src"))?.DisplayName == "UpdatedName",
                "Fork DisplayName mutation leaked into parent session.");
        }
    }

    private static void CheckByteIdenticalSavesWhenUnused(string root)
    {
        foreach (string? enc in new string?[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            string slotA = Path.Combine(root, $"bytes-a-{tag}.sim");
            string slotB = Path.Combine(root, $"bytes-b-{tag}.sim");
            var mf = new HostManifest(1, $"w-bytes", ["actorIds", "witnesses"],
                ["identity", "memory", "retrieval", "social", "network"])
            { CheckpointEncoding = enc };

            static void Populate(string path, HostManifest manifest, bool explicitNulls)
            {
                using var s = EngineSession.Connect(manifest, path);
                s.BindActor(explicitNulls
                    ? new("ha", "a", "person", Capabilities: ["witness"]) { DisplayName = null }
                    : new("ha", "a", "person", Capabilities: ["witness"]));
                s.BindActor(explicitNulls
                    ? new("hb", "b", "person", Capabilities: ["witness"]) { DisplayName = null }
                    : new("hb", "b", "person", Capabilities: ["witness"]));
                s.Observe(new("m1", 0, "Plain observation text.", ["a"]));
                s.RecordSocial(explicitNulls
                    ? new("s1", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear", Until: 20)
                    { Text = null, AlreadyObserved = null }
                    : new("s1", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear", Until: 20));
                s.RecordSocial(new("t1", 0, "a", "tell", Other: "b", Reference: "s1"));
                s.DefineSettlement(new("ns1", 0, "west"));
                s.DefineSettlement(new("ns2", 0, "east"));
                s.DefineRoute(new("nr1", 0, "road", "west", "east", 1, 1));
                s.SendDelayedMessage(new("nm1", 0, "a", "b", "west", "east", RouteId: "road", SourceEventId: "s1"));
                s.DeliverDelayedMessages(new("nd1", 1));
                s.Save();
            }

            Populate(slotA, mf, explicitNulls: false);
            Populate(slotB, mf, explicitNulls: true);
            byte[] aBytes = File.ReadAllBytes(slotA);
            byte[] bBytes = File.ReadAllBytes(slotB);
            Require(aBytes.AsSpan().SequenceEqual(bBytes), $"Saves differ when Part 2 fields are omitted/null ({tag}).");

            // Verify checkpoint JSON omits displayName, text, alreadyObserved, sourceName when unused
            var savedDoc = SaveEdits.Read(slotA);
            Require(!savedDoc["identities"]!.ToJsonString().Contains("\"displayName\"", StringComparison.Ordinal) &&
                    !savedDoc["social"]!.ToJsonString().Contains("\"text\"", StringComparison.Ordinal) &&
                    !savedDoc["social"]!.ToJsonString().Contains("\"alreadyObserved\"", StringComparison.Ordinal) &&
                    !savedDoc["network"]!.ToJsonString().Contains("\"text\"", StringComparison.Ordinal),
                $"Unused nullable Part 2 fields must be omitted from saved checkpoint JSON ({tag}).");
        }
    }
}
