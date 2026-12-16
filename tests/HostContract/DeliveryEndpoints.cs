#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class DeliveryEndpointsContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? contains = null) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            if (contains != null && !ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Wrong exception '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest MakeManifest(string world, string? encoding = null) =>
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = encoding
        };

    private static PendingStep StepToAwaiting(EngineSession session, string actorId, long maxUntil)
    {
        long batch = session.ReadAutonomy(new()).Batch;
        for (long target = session.ReadAutonomy(new()).Tick; target <= maxUntil;)
        {
            var cur = session.ReadAutonomy(new(actorId));
            if (cur.Actor?.Waiting == true && cur.Actor.Step != null)
                return cur.Actor.Step;
            long until = Math.Min(maxUntil, Math.Max(cur.Tick + 1, cur.NextTick ?? maxUntil));
            var page = session.AdvanceAutonomy(new(until, 64, ++batch));
            var updated = session.ReadAutonomy(new(actorId));
            if (updated.Actor?.Waiting == true && updated.Actor.Step != null)
                return updated.Actor.Step;
            target = page.Tick + 1;
        }
        throw new Exception($"Actor '{actorId}' did not reach an awaiting step by tick {maxUntil}.");
    }

    private static void DriveToCompletion(EngineSession session, string actorId, string orderId, long maxUntil)
    {
        for (int guard = 0; guard < 32; guard++)
        {
            var view = session.OrderStatus(new(orderId));
            if (view.Status == "delivered") return;
            var step = StepToAwaiting(session, actorId, maxUntil);
            var cur = session.ReadAutonomy(new(actorId)).Actor!;
            if (step.Work == null && step.ActionId == null)
            {
                session.RespondAutonomy(new(actorId, step.Token, true) { Elapsed = step.TravelTicks });
            }
            else if (step.Purpose == "deliver")
            {
                var w = step.Work!;
                session.RespondAutonomy(new(actorId, step.Token, true)
                {
                    Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Output, cur.Place, w.Source)
                });
                return;
            }
            else if (step.Purpose == "operate")
            {
                var w = step.Work!;
                session.RespondAutonomy(new(actorId, step.Token, true)
                {
                    Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Output, cur.Place, w.Source)
                });
            }
            else if (step.Purpose == "collect")
            {
                var w = step.Work!;
                session.RespondAutonomy(new(actorId, step.Token, true)
                {
                    Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Output, cur.Place, w.Source)
                });
            }
        }
        throw new Exception($"Order '{orderId}' failed to complete within step budget.");
    }

    private static Procedure SimpleCourierProcedure(string id = "courier") =>
        new(id, 1, [new("wrap", "raw", "sealed", 1)]);

    private static void SetupBasicWorld(EngineSession session, Site[] sites, string[] actors)
    {
        session.SetupAutonomy(new(sites, Execution: "host", Retention: 100));
        session.DefineProcedure(SimpleCourierProcedure());
        session.DefineNeed(new("energy", 100, 0));
        foreach (var id in actors)
        {
            session.BindActor(new(id, id, "worker"));
            session.AddNeed(new(id, "energy", 100));
            session.EnrollActor(new(id, sites[0].SiteId, 90));
        }
    }

    private static void TamperBehaviorAndExpectReject(HostManifest manifest, string slot, Action<JsonObject> mutate)
    {
        byte[] original = File.ReadAllBytes(slot);
        try
        {
            int nl = Array.IndexOf(original, (byte)'\n');
            Require(nl > 0, "Invalid checkpoint header.");
            string header = Encoding.UTF8.GetString(original, 0, nl + 1);
            byte[] body = original[(nl + 1 + 32)..];
            string jsonText;
            bool compressed = header != "SocietySim.Host/1\n";
            if (!compressed)
            {
                jsonText = Encoding.UTF8.GetString(body);
            }
            else
            {
                using var ms = new MemoryStream(body);
                using var br = new BrotliStream(ms, CompressionMode.Decompress);
                using var sr = new StreamReader(br, Encoding.UTF8);
                jsonText = sr.ReadToEnd();
            }

            var root = JsonNode.Parse(jsonText)!.AsObject();
            var behaviorNode = root["behavior"]!.AsObject();
            mutate(behaviorNode);

            byte[] nextPayload;
            if (!compressed)
            {
                nextPayload = Encoding.UTF8.GetBytes(root.ToJsonString());
            }
            else
            {
                using var ms = new MemoryStream();
                using (var br = new BrotliStream(ms, CompressionMode.Compress, leaveOpen: true))
                    br.Write(Encoding.UTF8.GetBytes(root.ToJsonString()));
                nextPayload = ms.ToArray();
            }
            byte[] digest = SHA256.HashData(nextPayload);
            using (var fs = File.Create(slot))
            {
                var hdrBytes = Encoding.UTF8.GetBytes(header);
                fs.Write(hdrBytes);
                fs.Write(digest);
                fs.Write(nextPayload);
            }
            Reject<InvalidDataException>(() =>
            {
                using var _ = EngineSession.Connect(manifest, slot);
            });
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    public static void Check(string directory)
    {
        // 1. Exact-destination default parity & opt-out
        {
            string slot = Path.Combine(directory, "ep-exact.sim");
            var manifest = MakeManifest("ep-exact");
            using var s = EngineSession.Connect(manifest, slot);
            SetupBasicWorld(s,
            [
                new("origin", ["A", "B"], []),
                new("A", ["origin"], []),
                new("B", ["origin"], [])
            ], ["c1"]);
            s.OpenOrder(new("ord-exact", "c1", "sub-exact", 1, "sealed", "courier", 1, "sealed", "A", "auth", 30));
            var v0 = s.OrderStatus(new("ord-exact"));
            Require(v0.Endpoints == null && v0.EndpointRevision == null && v0.EffectiveDeadline == null &&
                    v0.DeliveredSiteId == null, "Exact order must preserve null flexible metadata.");
            Reject<ArgumentException>(() => s.UpdateOrderEndpoints(
                new("ord-exact", "auth", 1, 0, [new("B")])), "Exact-destination");

            s.ReportFacility(new("c1", "A", "auth", 1, 0, false, true, []));
            s.ReportFacility(new("c1", "B", "auth", 1, 0, true, true, []));
            var blocked = s.OrderStatus(new("ord-exact"));
            Require(blocked.Status == "blocked" && blocked.Blocker == "access" && blocked.DeliveredSiteId == null,
                "Exact order must block rather than rerouting to B.");

            s.ReportFacility(new("c1", "A", "auth", 2, 0, true, true, []));
            DriveToCompletion(s, "c1", "ord-exact", 20);
            var done = s.OrderStatus(new("ord-exact"));
            Require(done.Status == "delivered" && done.SiteId == "A" && done.DeliveredSiteId == "A",
                "Exact order must deliver at A.");
        }

        // 2. Disproof #1: [A] only authorized -> close A after departure -> carrier retains subject and reports access obstacle
        {
            string slot = Path.Combine(directory, "ep-disproof1.sim");
            var manifest = MakeManifest("ep-disproof1");
            using var s = EngineSession.Connect(manifest, slot);
            SetupBasicWorld(s,
            [
                new("origin", ["A", "B"], []),
                new("A", ["origin", "B"], []),
                new("B", ["origin", "A"], [])
            ], ["c1"]);
            s.ReviseHabitat(new(1, "connect", "origin", "A", 2));
            s.OpenOrder(new("ord-d1", "c1", "sub-d1", 1, "sealed", "courier", 1, "sealed", "A", "auth", 30)
            {
                Endpoints = [new("A")]
            });
            s.ReportFacility(new("c1", "A", "auth", 1, 0, true, true, []));
            s.ReportFacility(new("c1", "B", "auth", 1, 0, true, true, []));

            // Carrier departs origin at tick 0 toward A (DueTick = 2)
            var b0 = s.ReadAutonomy(new()).Batch + 1;
            s.AdvanceAutonomy(new(1, 64, b0));
            long tMid = s.ReadAutonomy(new()).Tick;
            Require(s.ReadAutonomy(new("c1")).Actor!.Step is { Purpose: "seek", Destination: "A" },
                "Carrier must be en route toward A.");

            // Close A while carrier is in transit after departure (tick 1)
            s.ReportFacility(new("c1", "A", "auth", 2, tMid, false, true, []));
            var move1 = StepToAwaiting(s, "c1", 5);
            Require(move1.Purpose == "seek" && move1.Destination == "A", "Carrier completes current leg to A.");
            s.RespondAutonomy(new("c1", move1.Token, true) { Elapsed = move1.TravelTicks });

            var v = s.OrderStatus(new("ord-d1"));
            Require(v.Status == "blocked" && v.Blocker == "access" && v.Holder == "c1" && v.DeliveredSiteId == null,
                "Carrier with only [A] authorized must retain subject and report access obstacle.");
        }

        // 3. Disproof #2 & #3: [A, B] authorized + closer unauthorized C -> close A after departure -> excludes C, delivers once at B
        {
            string slot = Path.Combine(directory, "ep-disproof23.sim");
            var manifest = MakeManifest("ep-disproof23");
            using var s = EngineSession.Connect(manifest, slot);
            SetupBasicWorld(s,
            [
                new("origin", ["C", "A", "B"], []),
                new("C", ["origin", "A"], []),
                new("A", ["origin", "C", "B"], []),
                new("B", ["origin", "A"], [])
            ], ["c1"]);
            s.ReviseHabitat(new(1, "connect", "origin", "A", 2));
            s.ReviseHabitat(new(2, "connect", "origin", "B", 3));
            s.ReviseHabitat(new(3, "connect", "A", "B", 3));
            s.OpenOrder(new("ord-d23", "c1", "sub-d23", 1, "sealed", "courier", 1, "sealed", "A", "auth", 40)
            {
                Endpoints = [new("A", Preference: 10), new("B", Preference: 5)]
            });
            s.ReportFacility(new("c1", "C", "auth", 1, 0, true, true, []));
            s.ReportFacility(new("c1", "A", "auth", 1, 0, true, true, []));
            s.ReportFacility(new("c1", "B", "auth", 1, 0, true, true, []));

            var move1 = StepToAwaiting(s, "c1", 5);
            Require(move1.Purpose == "seek" && move1.Destination == "A", "Carrier must head toward preferred A first.");
            s.RespondAutonomy(new("c1", move1.Token, true) { Elapsed = move1.TravelTicks });
            long t = s.ReadAutonomy(new()).Tick;
            s.ReportFacility(new("c1", "A", "auth", 2, t, false, true, []));

            var nextMove = StepToAwaiting(s, "c1", 10);
            Require(nextMove.Purpose == "seek" && nextMove.Destination == "B",
                "Carrier must exclude closer unauthorized C (cost 1) and route toward B (cost 3).");
            s.RespondAutonomy(new("c1", nextMove.Token, true) { Elapsed = nextMove.TravelTicks });

            DriveToCompletion(s, "c1", "ord-d23", 20);
            var done = s.OrderStatus(new("ord-d23"));
            Require(done.Status == "delivered" && done.SiteId == "B" && done.DeliveredSiteId == "B",
                "Order must settle once at B.");
        }

        // 4. Preference ordering & delivery OperationCapacity claim creation + release on refusal and completion
        {
            string slot = Path.Combine(directory, "ep-cap.sim");
            var manifest = MakeManifest("ep-cap");
            using var s = EngineSession.Connect(manifest, slot);
            SetupBasicWorld(s,
            [
                new("origin", ["A", "B"], []),
                new("A", ["origin", "B"], []),
                new("B", ["origin", "A"], [])
            ], ["c1"]);
            s.ReviseHabitat(new(1, "connect", "origin", "B", 3));
            s.OpenOrder(new("ord-cap", "c1", "sub-cap", 2, "sealed", "courier", 1, "sealed", "A", "auth", 40)
            {
                Endpoints =
                [
                    new("A", Preference: 1),
                    new("B", Preference: 10, Capacity: new("dock", Slots: 1, PerUnit: true))
                ]
            });
            s.ReportFacility(new("c1", "A", "auth", 1, 0, true, true, []));
            s.ReportFacility(new("c1", "B", "auth", 1, 0, true, true, []));
            s.ReportCapacity(new("B", "dock", "auth", 1, 0, 2, true, Scope: "custody"));

            var delivStep = StepToAwaiting(s, "c1", 15);
            while (delivStep.Work == null && delivStep.Purpose == "seek")
            {
                s.RespondAutonomy(new("c1", delivStep.Token, true) { Elapsed = delivStep.TravelTicks });
                delivStep = StepToAwaiting(s, "c1", 25);
            }
            Require(delivStep.Purpose == "deliver" && s.ReadAutonomy(new("c1")).Actor!.Place == "B",
                "Preference 10 at B must beat closer preference 1 at A.");
            var capMid = s.CapacityStatus(new("B", "dock")).Pools[0];
            Require(capMid.Occupied == 2 && capMid.Available == 0 && capMid.Claims[0].OperationId == null &&
                    capMid.Claims[0].State == "active",
                "Delivery step must claim 2 active dock slots.");

            // Refusal releases capacity claim cleanly
            var w = delivStep.Work!;
            var refused = s.RespondAutonomy(new("c1", delivStep.Token, false)
            {
                Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Input, "B", w.Source, Failure: "unavailable")
            });
            Require(refused.Kind == "refused", "Expected refused outcome.");
            var capAfterRefuse = s.CapacityStatus(new("B", "dock")).Pools[0];
            Require(capAfterRefuse.Occupied == 0 && capAfterRefuse.Available == 2,
                "Refused delivery must release capacity claim.");

            // After refusing B at survey 1, carrier falls back to lower-preference A and completes delivery
            DriveToCompletion(s, "c1", "ord-cap", 35);
            var done = s.OrderStatus(new("ord-cap"));
            Require(done.Status == "delivered" && done.SiteId == "A" && done.DeliveredSiteId == "A",
                "Fallback to A after B capacity refusal should succeed.");
        }

        // 5. Disproof #4: Revoke B before settlement (with active delivery CapacityClaim) + plain & br2 save/reload pending -> reject stale success -> accept refusal -> reroute to A
        foreach (string? encoding in new string?[] { null, "br2" })
        {
            string tag = encoding ?? "plain";
            string slot = Path.Combine(directory, $"ep-disproof4-{tag}.sim");
            var manifest = MakeManifest($"ep-d4-{tag}", encoding);
            using (var s = EngineSession.Connect(manifest, slot))
            {
                SetupBasicWorld(s,
                [
                    new("B", ["A"], []),
                    new("A", ["B"], [])
                ], ["c1"]);
                s.OpenOrder(new("ord-d4", "c1", "sub-d4", 1, "sealed", "courier", 1, "sealed", "B", "auth", 30)
                {
                    Endpoints =
                    [
                        new("B", Preference: 10, Capacity: new("dock", Slots: 1)),
                        new("A", Preference: 2)
                    ]
                });
                s.ReportFacility(new("c1", "B", "auth", 1, 0, true, true, []));
                s.ReportFacility(new("c1", "A", "auth", 1, 0, true, true, []));
                s.ReportCapacity(new("B", "dock", "auth", 1, 0, 1, true, Scope: "operation"));

                var step = StepToAwaiting(s, "c1", 5);
                Require(step.Purpose == "deliver" && s.ReadAutonomy(new("c1")).Actor!.Place == "B",
                    $"Expected pending deliver at B ({tag}).");
                long t = s.ReadAutonomy(new()).Tick;
                // Revoke B while deliver is pending!
                Require(s.UpdateOrderEndpoints(new("ord-d4", "auth", 1, t, [new("A", Preference: 2)])),
                    "Should revoke B before settlement.");
                s.Save();
            }

            using (var s2 = EngineSession.Connect(manifest, slot))
            {
                var st = s2.OrderStatus(new("ord-d4"));
                Require(st.Status == "pending" && st.EndpointRevision == 1 && st.Endpoints!.Length == 1 &&
                        st.Endpoints[0].SiteId == "A", $"Reloaded order should keep revoked pending step ({tag}).");
                var step = s2.ReadAutonomy(new("c1")).Actor!.Step!;
                var w = step.Work!;
                Reject<ArgumentException>(() => s2.RespondAutonomy(new("c1", step.Token, true)
                {
                    Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Output, "B", w.Source)
                }), "Reconcile");

                var refused = s2.RespondAutonomy(new("c1", step.Token, false)
                {
                    Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Input, "B", w.Source, Failure: "access")
                });
                Require(refused.Kind == "refused", $"Expected refusal ({tag}).");
                Require(s2.CapacityStatus(new("B", "dock")).Pools[0].Occupied == 0,
                    $"Refusal after reload must release delivery capacity claim ({tag}).");

                DriveToCompletion(s2, "c1", "ord-d4", 20);
                var done = s2.OrderStatus(new("ord-d4"));
                Require(done.Status == "delivered" && done.SiteId == "A" && done.DeliveredSiteId == "A",
                    $"After refusal carrier must reroute and deliver at A ({tag}).");
                s2.Save();
            }
        }

        // 6. Disproof #5: Reload (plain & br2) after delivery -> repeated exact receipt idempotent + later-tick UpdateOrderEndpoints replay
        foreach (string? encoding in new string?[] { null, "br2" })
        {
            string tag = encoding ?? "plain";
            string slot = Path.Combine(directory, $"ep-disproof5-{tag}.sim");
            var manifest = MakeManifest($"ep-d5-{tag}", encoding);
            HostResult deliveredReceipt;
            LifeEvent firstOutcome;
            OrderEndpointsUpdate appliedUpdate;
            using (var s = EngineSession.Connect(manifest, slot))
            {
                SetupBasicWorld(s,
                [
                    new("origin", ["B"], []),
                    new("B", ["origin"], [])
                ], ["c1"]);
                s.OpenOrder(new("ord-d5", "c1", "sub-d5", 1, "sealed", "courier", 1, "sealed", "origin", "auth", 30)
                {
                    Endpoints = [new("origin", Preference: 1)]
                });
                appliedUpdate = new("ord-d5", "auth", 1, 0, [new("B", Preference: 5)]);
                Require(s.UpdateOrderEndpoints(appliedUpdate), "Update should apply at tick 0.");
                s.ReportFacility(new("c1", "B", "auth", 1, 0, true, true, []));
                s.ReportFacility(new("c1", "origin", "auth", 1, 0, true, true, []));

                var step = StepToAwaiting(s, "c1", 5);
                while (step.Work == null && step.Purpose == "seek")
                {
                    s.RespondAutonomy(new("c1", step.Token, true) { Elapsed = step.TravelTicks });
                    step = StepToAwaiting(s, "c1", 10);
                }
                Require(step.Purpose == "deliver" && s.ReadAutonomy(new("c1")).Actor!.Place == "B",
                    $"Expected deliver at B ({tag}).");
                var w = step.Work!;
                deliveredReceipt = new("c1", step.Token, true)
                {
                    Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Output, "B", w.Source)
                };
                firstOutcome = s.RespondAutonomy(deliveredReceipt);
                Require(firstOutcome.Kind == "delivered", $"First outcome should deliver ({tag}).");
                s.Save();
            }

            using (var s2 = EngineSession.Connect(manifest, slot))
            {
                var replayed = s2.RespondAutonomy(deliveredReceipt);
                Require(replayed == firstOutcome, $"Exact receipt replay after {tag} reload must return identical result.");
                var done = s2.OrderStatus(new("ord-d5"));
                Require(done.SiteId == "B" && done.DeliveredSiteId == "B" && done.Completed == 0,
                    $"Single completion invariant must hold after {tag} reload.");

                // Test later-tick UpdateOrderEndpoints idempotency on a still-open flexible order
                s2.OpenOrder(new("ord-replay", "c1", "sub-rep", 1, "sealed", "courier", 1, "sealed", "B", "auth", 50)
                {
                    Endpoints = [new("B")]
                });
                long tNow = s2.ReadAutonomy(new()).Tick;
                var upd2 = new OrderEndpointsUpdate("ord-replay", "auth", 1, tNow, [new("B"), new("origin")]);
                Require(s2.UpdateOrderEndpoints(upd2), "Initial update must apply.");
                s2.AdvanceAutonomy(new(tNow + 1, 64, s2.ReadAutonomy(new()).Batch + 1));
                Require(!s2.UpdateOrderEndpoints(upd2), "Later-tick replay of applied OrderEndpointsUpdate must return false.");
            }
        }

        // 7. Disproof #6: Ambiguous first delivery (Waiting == true) at A must be reconciled before any reroute to open B
        {
            string slot = Path.Combine(directory, "ep-disproof6.sim");
            var manifest = MakeManifest("ep-disproof6");
            using var s = EngineSession.Connect(manifest, slot);
            SetupBasicWorld(s,
            [
                new("A", ["B"], []),
                new("B", ["A"], [])
            ], ["c1"]);
            s.OpenOrder(new("ord-d6", "c1", "sub-d6", 1, "sealed", "courier", 1, "sealed", "A", "auth", 30)
            {
                Endpoints = [new("A", Preference: 10), new("B", Preference: 5)]
            });
            s.ReportFacility(new("c1", "A", "auth", 1, 0, true, true, []));
            s.ReportFacility(new("c1", "B", "auth", 1, 0, true, true, []));

            var step = StepToAwaiting(s, "c1", 5);
            Require(step.Purpose == "deliver" && s.ReadAutonomy(new("c1")).Actor!.Place == "A",
                "Carrier must enter awaiting deliver at A.");
            long t = s.ReadAutonomy(new()).Tick;
            s.ReportFacility(new("c1", "A", "auth", 2, t, true, false, []));
            // Advancing while Waiting == true must NOT abandon pending A delivery or reroute to open B
            var batch = s.ReadAutonomy(new()).Batch + 1;
            var res = s.AdvanceAutonomy(new(t + 3, 64, batch));
            Require(res.Waiting == 1 && s.ReadAutonomy(new("c1")).Actor!.Step!.Token == step.Token &&
                    s.OrderStatus(new("ord-d6")).DeliveredSiteId == null,
                "Ambiguous awaiting delivery at A must stay pending without rerouting.");

            var w = step.Work!;
            Reject<ArgumentException>(() => s.RespondAutonomy(new("c1", step.Token, true)
            {
                Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Output, "A", w.Source)
            }), "Reconcile");
            Require(s.RespondAutonomy(new("c1", step.Token, false)
            {
                Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Input, "A", w.Source, Failure: "destinationFull")
            }).Kind == "refused", "Host must reconcile ambiguous delivery at A as refused.");

            DriveToCompletion(s, "c1", "ord-d6", 20);
            Require(s.OrderStatus(new("ord-d6")).DeliveredSiteId == "B",
                "Only after A refusal should carrier reroute to open B.");
        }

        // 8. Authority-revisioned deadline & invalid update rejections
        {
            string slot = Path.Combine(directory, "ep-deadline.sim");
            var manifest = MakeManifest("ep-deadline");
            using var s = EngineSession.Connect(manifest, slot);
            SetupBasicWorld(s,
            [
                new("origin", ["dest"], []),
                new("dest", ["origin"], [])
            ], ["c1"]);
            s.ReviseHabitat(new(1, "connect", "origin", "dest", 3));
            s.OpenOrder(new("ord-dl", "c1", "sub-dl", 1, "sealed", "courier", 1, "sealed", "dest", "auth", 2)
            {
                Endpoints = [new("dest")]
            });
            s.ReportFacility(new("c1", "dest", "auth", 1, 0, true, true, []));
            var b0 = s.OrderStatus(new("ord-dl"));
            Require(b0.Status == "blocked" && b0.Blocker == "deadline", "Tight deadline should block initially.");

            // Negative validations
            Reject<ArgumentException>(() => s.UpdateOrderEndpoints(new("ord-dl", "wrong", 1, 0, [new("dest")], 20)), "Unauthorized");
            Reject<ArgumentException>(() => s.UpdateOrderEndpoints(new("ord-dl", "auth", 2, 0, [new("dest")], 20)), "out-of-order");
            Reject<ArgumentException>(() => s.UpdateOrderEndpoints(new("ord-dl", "auth", 1, 1, [new("dest")], 20)), "clock");
            Reject<ArgumentException>(() => s.UpdateOrderEndpoints(new("ord-dl", "auth", 1, 0, [], 20)), "between 1 and 32");
            Reject<ArgumentException>(() => s.UpdateOrderEndpoints(new("ord-dl", "auth", 1, 0, [new("dest"), new("dest")], 20)), "duplicate");

            Require(s.UpdateOrderEndpoints(new("ord-dl", "auth", 1, 0, [new("dest")], 25)), "Extending deadline should apply.");
            Require(s.OrderStatus(new("ord-dl")).EffectiveDeadline == 25, "OrderStatus should show extended deadline.");
            DriveToCompletion(s, "c1", "ord-dl", 20);
            Require(s.OrderStatus(new("ord-dl")).DeliveredSiteId == "dest", "Extended deadline allows completion.");
            Reject<ArgumentException>(() => s.UpdateOrderEndpoints(new("ord-dl", "auth", 2, s.ReadAutonomy(new()).Tick, [new("origin")])),
                "finished");
        }

        // 9. Forager domain: flexible ShortageOrder with permitted caches [cacheA, cacheB], unauthorized closer cacheC, DepositOrder/ReportPickup, retire cacheA -> deliver cacheB
        {
            string slot = Path.Combine(directory, "ep-forager.sim");
            var manifest = MakeManifest("ep-forager");
            using var s = EngineSession.Connect(manifest, slot);
            s.SetupAutonomy(new(
            [
                new("camp", ["cacheC", "cacheA", "cacheB"], []),
                new("cacheC", ["camp"], []),
                new("cacheA", ["camp"], []),
                new("cacheB", ["camp"], [])
            ], Execution: "host", Retention: 100));
            s.ReviseHabitat(new(1, "connect", "camp", "cacheA", 2));
            s.ReviseHabitat(new(2, "connect", "camp", "cacheB", 3));
            s.DefineProcedure(new("pack", 1, [new("dry", "raw", "packed", 1)]));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("forager", "forager", "forager"));
            s.AddNeed(new("forager", "energy", 100));
            s.EnrollActor(new("forager", "camp", 90));

            s.PostShortageOrder(new("tkt-1", "ord-for", "bundle-1", 1, "raw", "pack", 1, "packed",
                "cacheA", "warden", 40)
            {
                Endpoints = [new("cacheA", Preference: 10), new("cacheB", Preference: 5)]
            });
            s.ReportFacility(new("forager", "camp", "warden", 1, 0, true, false, []));
            s.ReportFacility(new("forager", "cacheC", "warden", 1, 0, true, true, []));
            s.ReportFacility(new("forager", "cacheA", "warden", 1, 0, true, true, []));
            s.ReportFacility(new("forager", "cacheB", "warden", 1, 0, true, true, []));

            // Forager claims shortage autonomously and completes pack at camp
            var opStep = StepToAwaiting(s, "forager", 5);
            Require(opStep.Purpose == "operate", "Forager should claim flexible shortage ticket and pack raw->packed.");
            var ow = opStep.Work!;
            s.RespondAutonomy(new("forager", opStep.Token, true)
            {
                Work = new(ow.OrderId, ow.SubjectId, ow.Quantity, ow.Output, "camp", ow.Source)
            });

            // Deposit at camp stationary cache, retire cacheA -> ticket must remain alive, pick up, deliver at cacheB!
            long tDep = s.ReadAutonomy(new()).Tick;
            Require(s.DepositOrder(new("ord-for", "forager", "bundle-1", 1, "packed", "camp", "warden", 0, 1, tDep, tDep, 1)),
                "Stationary deposit at camp should succeed.");
            s.ReviseHabitat(new(3, "retire", "cacheA"));
            var midShortage = s.ShortageStatus(new("tkt-1")).Tickets[0];
            Require(midShortage.Status == "claimed" && midShortage.EffectiveDeadline == 40,
                "Retiring cacheA must not expire flexible shortage ticket while cacheB remains open.");
            Require(s.ReportPickup(new("ord-for", "forager", "bundle-1", 1, "packed", "camp", "warden", 0, 1, 1, tDep, 1, "ready")),
                "Pickup report should apply.");

            DriveToCompletion(s, "forager", "ord-for", 25);
            var vDone = s.OrderStatus(new("ord-for"));
            var stDone = s.ShortageStatus(new("tkt-1")).Tickets[0];
            vDone.Order.Endpoints![0] = new("camp");
            stDone.Order.Endpoints![0] = new("camp");
            Require(s.OrderStatus(new("ord-for")).Order.Endpoints![0].SiteId == "cacheA" &&
                    s.ShortageStatus(new("tkt-1")).Tickets[0].Order.Endpoints![0].SiteId == "cacheA",
                "Mutating returned view Order.Endpoints must not alias engine state.");
            Require(vDone.Status == "delivered" && vDone.SiteId == "cacheB" && vDone.DeliveredSiteId == "cacheB",
                "Forager order should bypass closer cacheC and settle at cacheB.");
            Require(stDone.Status == "delivered" && stDone.DeliveredSiteId == "cacheB",
                "ShortageStatus should record delivery at cacheB.");
        }

        // 10. Tampered checkpoint rejection on endpoint state
        {
            string slot = Path.Combine(directory, "ep-tamper.sim");
            var manifest = MakeManifest("ep-tamper", encoding: null);
            using (var s = EngineSession.Connect(manifest, slot))
            {
                SetupBasicWorld(s,
                [
                    new("B", ["A"], []),
                    new("A", ["B"], [])
                ], ["c1"]);
                s.OpenOrder(new("ord-tmp", "c1", "sub-tmp", 1, "sealed", "courier", 1, "sealed", "B", "auth", 30)
                {
                    Endpoints = [new("B", Capacity: new("dock", 1)), new("A")]
                });
                s.UpdateOrderEndpoints(new("ord-tmp", "auth", 1, 0, [new("B", Capacity: new("dock", 1)), new("A")], 25));
                s.Save();
            }
            TamperBehaviorAndExpectReject(manifest, slot, b =>
            {
                var batch = b["autonomy"]!["work"]!["batches"]![0]!.AsObject();
                batch["endpointRevision"] = 2;
            });
            TamperBehaviorAndExpectReject(manifest, slot, b =>
            {
                var batch = b["autonomy"]!["work"]!["batches"]![0]!.AsObject();
                batch["endpointDeadline"] = 20;
            });
        }

        // 11. Challenger regression checks:
        // (a) UpdateOrderEndpoints adds Capacity while deliver step without claim is pending -> save/reload + refusal + reroute
        // (b) Extend deadline -> deposit readyAt=40 -> shorten deadline=30 -> save/reload cleanly
        {
            string slot = Path.Combine(directory, "ep-challenger-addcap.sim");
            var manifest = MakeManifest("ep-challenger-addcap");
            using (var s = EngineSession.Connect(manifest, slot))
            {
                SetupBasicWorld(s,
                [
                    new("B", ["A"], []),
                    new("A", ["B"], [])
                ], ["c1"]);
                s.OpenOrder(new("ord-addcap", "c1", "sub-addcap", 1, "sealed", "courier", 1, "sealed", "B", "auth", 30)
                {
                    Endpoints = [new("B", Preference: 10), new("A", Preference: 2)]
                });
                s.ReportFacility(new("c1", "B", "auth", 1, 0, true, true, []));
                s.ReportFacility(new("c1", "A", "auth", 1, 0, true, true, []));

                var step = StepToAwaiting(s, "c1", 5);
                Require(step.Purpose == "deliver" && step.Work!.CapacityClaim == null,
                    "Initial deliver step should have no capacity claim.");
                long t = s.ReadAutonomy(new()).Tick;
                Require(s.UpdateOrderEndpoints(new("ord-addcap", "auth", 1, t,
                    [new("B", Preference: 10, Capacity: new("dock", 1)), new("A", Preference: 2)])),
                    "Adding capacity while deliver is pending should apply.");
                s.Save();
            }
            using (var s2 = EngineSession.Connect(manifest, slot))
            {
                var step = s2.ReadAutonomy(new("c1")).Actor!.Step!;
                var w = step.Work!;
                Reject<ArgumentException>(() => s2.RespondAutonomy(new("c1", step.Token, true)
                {
                    Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Output, "B", w.Source)
                }), "Reconcile");
                Require(s2.RespondAutonomy(new("c1", step.Token, false)
                {
                    Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Input, "B", w.Source, Failure: "unavailable")
                }).Kind == "refused", "Refusal should reconcile safely.");
                DriveToCompletion(s2, "c1", "ord-addcap", 20);
                Require(s2.OrderStatus(new("ord-addcap")).DeliveredSiteId == "A",
                    "Carrier should reroute and deliver at A after refusal.");
            }
        }
        {
            string slot = Path.Combine(directory, "ep-challenger-depdl.sim");
            var manifest = MakeManifest("ep-challenger-depdl");
            using (var s = EngineSession.Connect(manifest, slot))
            {
                SetupBasicWorld(s,
                [
                    new("origin", ["A"], []),
                    new("A", ["origin"], [])
                ], ["c1"]);
                s.OpenOrder(new("ord-ddl", "c1", "sub-ddl", 1, "sealed", "courier", 1, "sealed", "A", "auth", 20)
                {
                    Endpoints = [new("A")]
                });
                s.ReportFacility(new("c1", "origin", "auth", 1, 0, true, false, []));
                s.ReportFacility(new("c1", "A", "auth", 1, 0, true, true, []));
                Require(s.UpdateOrderEndpoints(new("ord-ddl", "auth", 1, 0, [new("A")], 50)),
                    "Extend deadline to 50.");
                Require(s.DepositOrder(new("ord-ddl", "c1", "sub-ddl", 1, "sealed", "origin", "auth", 0, 1, 0, 40, 1)),
                    "Deposit with readyAt=40 under extended deadline 50.");
                Require(s.UpdateOrderEndpoints(new("ord-ddl", "auth", 2, 0, [new("A")], 30)),
                    "Shorten deadline to 30 while deposit readyAt=40.");
                s.Save();
            }
            using (var s2 = EngineSession.Connect(manifest, slot))
            {
                var view = s2.OrderStatus(new("ord-ddl"));
                Require(view.EffectiveDeadline == 30 && view.Deposit?.ReadyAt == 40,
                    "Checkpoint with tightened deadline below deposit ReadyAt must reload cleanly.");
            }
        }

        Console.WriteLine("PASS: C# delivery endpoints contract, 6 disproofs, preference/capacity claims, plain/br2 reloads, forager custody and tamper rejection.");
    }
}
