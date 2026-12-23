#nullable enable
using SocietySim.Hosting;

internal static class SocialTellableContract
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string contains) where T : Exception
    {
        try
        {
            attempt();
        }
        catch (T ex)
        {
            if (!ex.Message.Contains(contains, StringComparison.Ordinal))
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
        CheckTellRefusalReasonsAndReplay(root);
        CheckTellableFiltersOrderingAndParity(root);
        Console.WriteLine("PASS: #372 distinct tell refusal reasons, socialTellable filtering/ordering, AsOfTick, exit isolation, and plain/br2 save parity.");
    }

    private static void Bind(EngineSession s, params string[] actors)
    {
        foreach (string a in actors)
            s.BindActor(new($"host-{a}", a, "resident", Capabilities: ["witness"]));
    }

    private static void CheckTellRefusalReasonsAndReplay(string root)
    {
        string slot = Path.Combine(root, "social-tell-refusals.sim");
        var mf = new HostManifest(1, "w-tell-refusals", ["actorIds"], ["identity", "social"]);
        using var s = EngineSession.Connect(mf, slot);
        Bind(s, "a", "b", "c", "d", "e", "f", "g");

        // 1. Missing recipient (other omitted or null)
        s.RecordSocial(new("see-1", 1, "a", "see", Subject: "well", Predicate: "water", Value: "clear", Until: 20));
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-no-other", 1, "a", "tell", Reference: "see-1")),
            "Tell requires a recipient in other.");

        // 2. Speaker lacks reference (unknown or missing)
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-missing-ref", 1, "a", "tell", Other: "b")),
            "Speaker does not hold the referenced social report.");
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-unknown-ref", 1, "a", "tell", Other: "b", Reference: "no-such-origin")),
            "Speaker does not hold the referenced social report.");
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-not-held", 1, "b", "tell", Other: "c", Reference: "see-1")),
            "Speaker does not hold the referenced social report.");

        // 3. Private report
        s.RecordSocial(new("see-priv", 2, "a", "see", Subject: "vault", Predicate: "lock", Value: "jammed", Private: true, Until: 20));
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-priv", 2, "a", "tell", Other: "b", Reference: "see-priv")),
            "Private social report cannot be told.");

        // 4. Retracted report when recipient already lacks it OR still throws after duplicate-holder
        s.RecordSocial(new("see-wd", 3, "a", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 30));
        Require(s.RecordSocial(new("tell-wd-b", 3, "a", "tell", Other: "b", Reference: "see-wd")), "Tell before withdrawal failed.");
        // Exact replay -> applied: false; duplicate holder while valid -> applied: false
        Require(!s.RecordSocial(new("tell-wd-b", 3, "a", "tell", Other: "b", Reference: "see-wd")),
            "Exact tell replay should return false.");
        Require(!s.RecordSocial(new("tell-wd-b-dup", 4, "a", "tell", Other: "b", Reference: "see-wd")),
            "Duplicate valid tell should return false.");

        // Withdrawal stops future telling of original AND prevents retraction if listener never heard original
        s.RecordSocial(new("wd-1", 5, "a", "withdraw", Reference: "see-wd"));
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-withdrawn", 5, "a", "tell", Other: "c", Reference: "see-wd")),
            "Social report has been withdrawn.");
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-withdrawn-dup", 5, "a", "tell", Other: "b", Reference: "see-wd")),
            "Social report has been withdrawn.");

        // 7. Recipient missing retracted original cannot receive withdrawal
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-wd-unheard", 5, "a", "tell", Other: "c", Reference: "wd-1")),
            "Recipient has not heard the report being retracted.");
        // B DID hear original -> B accepts withdrawal cleanly
        Require(s.RecordSocial(new("tell-wd-heard", 5, "a", "tell", Other: "b", Reference: "wd-1")),
            "Retraction tell to prior recipient failed.");

        // 5. Expired report (tick >= Until) still throws even if b already heard it
        s.RecordSocial(new("see-exp", 6, "a", "see", Subject: "road", Predicate: "mud", Value: "deep", Until: 10));
        Require(s.RecordSocial(new("tell-exp-ok", 9, "a", "tell", Other: "b", Reference: "see-exp")),
            "Tell strictly before Until should succeed.");
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-exp-fail", 10, "a", "tell", Other: "c", Reference: "see-exp")),
            "Social report has expired.");
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-exp-dup", 10, "a", "tell", Other: "b", Reference: "see-exp")),
            "Social report has expired.");

        // 6. Maximum 4 hops: a (0) -> b (1) -> c (2) -> d (3) -> e (4), e -> f refused
        s.RecordSocial(new("see-hops", 10, "a", "see", Subject: "bridge", Predicate: "span", Value: "intact", Until: 50));
        Require(s.RecordSocial(new("hop-1", 10, "a", "tell", Other: "b", Reference: "see-hops")), "Hop 1 failed.");
        Require(s.RecordSocial(new("hop-2", 10, "b", "tell", Other: "c", Reference: "see-hops")), "Hop 2 failed.");
        Require(s.RecordSocial(new("hop-3", 10, "c", "tell", Other: "d", Reference: "see-hops")), "Hop 3 failed.");
        Require(s.RecordSocial(new("hop-4", 10, "d", "tell", Other: "e", Reference: "see-hops")), "Hop 4 failed.");
        Reject<ArgumentException>(() => s.RecordSocial(new("hop-5", 10, "e", "tell", Other: "f", Reference: "see-hops")),
            "Social report has reached the maximum relay depth of 4 hops.");
        // Re-telling hop-4 to g fails even if already heard; f has same origin -> d->e is hop 4, e->f refuses
        Reject<ArgumentException>(() => s.RecordSocial(new("hop-5-e-d", 10, "e", "tell", Other: "d", Reference: "see-hops")),
            "Social report has reached the maximum relay depth of 4 hops.");
    }

    private static void CheckTellableFiltersOrderingAndParity(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"social-tellable-{tag}.sim");
            var mf = new HostManifest(1, $"w-tellable-{tag}", ["actorIds"], ["identity", "social"])
            {
                CheckpointEncoding = enc
            };

            SocialTellableView beforeSaveAll;
            SocialTellableView beforeSaveFiltered;
            SocialTellableView beforeSavePast;

            using (var s = EngineSession.Connect(mf, slot))
            {
                Bind(s, "a", "b", "c", "d", "e", "gone");

                // Multiple tellable observations + ordering checks (Received desc, Observed desc, Origin asc)
                s.RecordSocial(new("obs-b", 5, "a", "see", Subject: "market", Predicate: "grain", Value: "full", Until: 40));
                s.RecordSocial(new("obs-a", 5, "a", "see", Subject: "market", Predicate: "salt", Value: "scarce", Until: 40));

                // Already known by b
                s.RecordSocial(new("obs-known", 6, "a", "see", Subject: "well", Predicate: "depth", Value: "high", Until: 40));
                Require(s.RecordSocial(new("t-known", 7, "a", "tell", Other: "b", Reference: "obs-known")), "Failed to share obs-known.");

                // Private -> never tellable
                s.RecordSocial(new("obs-priv", 8, "a", "see", Subject: "cellar", Predicate: "key", Value: "hidden", Private: true, Until: 40));

                // Expiring -> visible before 15, gone at >= 15
                s.RecordSocial(new("obs-exp15", 9, "a", "see", Subject: "ferry", Predicate: "queue", Value: "long", Until: 15));

                // Withdrawn at tick 16 -> visible at tick 14, gone at tick 16; withdrawal visible to b (who heard it) and NOT to c (who didn't)
                s.RecordSocial(new("obs-wd", 10, "a", "see", Subject: "bell", Predicate: "crack", Value: "minor", Until: 40));
                Require(s.RecordSocial(new("t-wd-b", 11, "a", "tell", Other: "b", Reference: "obs-wd")), "Failed to share obs-wd to b.");

                s.RecordSocial(new("obs-late", 12, "a", "see", Subject: "bridge", Predicate: "toll", Value: "low", Until: 40));

                // Relay to hop 4 holder h4 (b -> c -> d -> e -> h4); hop 4 report is never tellable from h4
                s.RecordSocial(new("obs-hop", 12, "b", "see", Subject: "path", Predicate: "grade", Value: "steep", Until: 40));
                s.RecordSocial(new("th1", 12, "b", "tell", Other: "c", Reference: "obs-hop"));
                s.RecordSocial(new("th2", 12, "c", "tell", Other: "d", Reference: "obs-hop"));
                s.RecordSocial(new("th3", 12, "d", "tell", Other: "e", Reference: "obs-hop"));
                Bind(s, "h4");
                Require(s.RecordSocial(new("th4", 12, "e", "tell", Other: "h4", Reference: "obs-hop")), "Failed hop 4 to h4.");
                Require(s.ReadTellable(new("h4", "c")).Reports.All(r => r.Origin != "obs-hop"), "c already knows it");
                Require(s.ReadTellable(new("h4", "a")).Reports.Length == 0, "Hop-4 holder h4 should have 0 tellable reports.");

                s.RecordSocial(new("wd-bell", 16, "a", "withdraw", Reference: "obs-wd"));

                // At tick 16: a -> b should contain wd-bell (16), obs-late (12), obs-a (5), obs-b (5);
                // obs-wd was retracted, obs-exp15 expired, obs-priv private, obs-known already known.
                beforeSaveAll = s.ReadTellable(new("a", "b"));
                Require(beforeSaveAll.Tick == 16 && beforeSaveAll.TotalEligible == 4 &&
                        beforeSaveAll.Reports.Select(r => r.Origin).SequenceEqual(["wd-bell", "obs-late", "obs-a", "obs-b"]),
                    $"Unexpected tellable origins for a->b: [{string.Join(", ", beforeSaveAll.Reports.Select(r => r.Origin))}]");

                // a -> c lacks wd-bell (since c never heard obs-wd) and includes obs-known (6)
                var toC = s.ReadTellable(new("a", "c", Limit: 2));
                Require(toC.TotalEligible == 4 &&
                        toC.Reports.Select(r => r.Origin).SequenceEqual(["obs-late", "obs-known"]),
                    "Limit truncation + TotalEligible mismatch for a->c.");

                // Subject and Predicate filters
                beforeSaveFiltered = s.ReadTellable(new("a", "b", Subject: "market", Predicate: "salt"));
                Require(beforeSaveFiltered.TotalEligible == 1 &&
                        beforeSaveFiltered.Reports.Select(r => r.Origin).SequenceEqual(["obs-a"]),
                    "Subject+Predicate filter failed in ReadTellable.");

                // AsOfTick past view (tick 14): wd-bell not yet sent, obs-wd NOT withdrawn yet, obs-exp15 NOT expired yet!
                beforeSavePast = s.ReadTellable(new("a", "b", AsOfTick: 14));
                Require(beforeSavePast.Tick == 14 && beforeSavePast.TotalEligible == 4 &&
                        beforeSavePast.Reports.Select(r => r.Origin).SequenceEqual(["obs-late", "obs-exp15", "obs-a", "obs-b"]),
                    "Historical AsOfTick view failed in ReadTellable.");

                // Exited actor isolation returns empty
                Require(s.RecordSocial(new("gone-see", 16, "gone", "see", Subject: "gate", Predicate: "mud", Value: "dry", Until: 40)),
                    "gone observation failed.");
                s.RecordSocial(new("gone-exit", 16, "gone", "exit"));
                var fromGone = s.ReadTellable(new("gone", "b"));
                var toGone = s.ReadTellable(new("a", "gone"));
                Require(fromGone.Reports.Length == 0 && fromGone.TotalEligible == 0 &&
                        toGone.Reports.Length == 0 && toGone.TotalEligible == 0,
                    "Exited actor should return empty tellable view.");

                // Input validation checks
                Reject<ArgumentException>(() => s.ReadTellable(new("a", "a")), "distinct");
                Reject<ArgumentException>(() => s.ReadTellable(new("a", "unknown")), "Unknown actor");
                Reject<ArgumentException>(() => s.ReadTellable(new("a", "b", Limit: 0)), "between 1 and 256");
                Reject<ArgumentException>(() => s.ReadTellable(new("a", "b", Limit: 257)), "between 1 and 256");
                Reject<ArgumentException>(() => s.ReadTellable(new("a", "b", Subject: "  ")), "subject");
                Reject<ArgumentException>(() => s.ReadTellable(new("a", "b", Predicate: "")), "predicate");
                Reject<ArgumentException>(() => s.ReadTellable(new("a", "b", AsOfTick: -1)), "asOfTick");

                s.Save();
            }

            using (var re = EngineSession.Connect(mf, slot))
            {
                var afterSaveAll = re.ReadTellable(new("a", "b"));
                var afterSaveFiltered = re.ReadTellable(new("a", "b", Subject: "market", Predicate: "salt"));
                var afterSavePast = re.ReadTellable(new("a", "b", AsOfTick: 14));
                Require(afterSaveAll.TotalEligible == beforeSaveAll.TotalEligible &&
                        afterSaveAll.Reports.SequenceEqual(beforeSaveAll.Reports) &&
                        afterSaveFiltered.Reports.SequenceEqual(beforeSaveFiltered.Reports) &&
                        afterSavePast.Reports.SequenceEqual(beforeSavePast.Reports),
                    $"ReadTellable save/reopen parity failed ({tag}).");

                // 1-to-1 invariant: telling every returned report succeeds and empties ReadTellable
                int idx = 0;
                foreach (var rep in afterSaveAll.Reports)
                {
                    Require(re.RecordSocial(new($"drain-{idx++}", afterSaveAll.Tick, "a", "tell", Other: "b", Reference: rep.Origin)),
                        $"Failed telling eligible report {rep.Origin} returned by ReadTellable.");
                }
                var drained = re.ReadTellable(new("a", "b"));
                Require(drained.TotalEligible == 0 && drained.Reports.Length == 0,
                    "ReadTellable not empty after telling all eligible reports.");
            }
        }
    }
}
