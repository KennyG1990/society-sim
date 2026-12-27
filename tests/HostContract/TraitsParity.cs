#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using SocietySim.Hosting;

internal static class TraitsParityContract
{
    private static readonly (string? Encoding, long Bytes, string Hash)[] FixedV6Baselines =
    [
        (null, 653767L, "0FFB9F0304EB78E1"),
        ("br1", 158177L, "4FEF10EBA72DAC64"),
        ("br2", 156369L, "4EF7B5067C7A6383")
    ];

    public static void Check(string directory)
    {
        foreach (var (encoding, expectedBytes, expectedHash) in FixedV6Baselines)
        {
            using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long bytes = 0;
            for (int seed = 0; seed < 100; seed++)
            {
                var dice = new Random(seed ^ 0x5A17);
                string slot = Path.Combine(directory, $"tv6-{encoding ?? "plain"}-{seed}.sim");
                var mf = new HostManifest(1, $"tv6-{seed}",
                    ["actorIds", "witnesses", "opportunities", "actionOutcomes", "reportIntents"],
                    ["identity", "memory", "behavior", "skills", "affect", "social"])
                {
                    CheckpointEncoding = encoding,
                    Compaction = encoding == "br2" ? new(dice.Next(4), 2, 2) : null
                };
                using (var game = EngineSession.Connect(mf, slot))
                {
                    game.DefineNeed(new("food", 100, 1 + dice.Next(3), 1 + dice.Next(4)));
                    game.DefineNeed(new("rest", 100, dice.Next(3), 1 + dice.Next(3)));
                    game.DefineResource(new("bread", 1_000));
                    game.DefineResource(new("cot", 100));
                    game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 25)]) { Family = "kitchen" });
                    game.DefineAction(new("nap", 1, "cot", 1, 1, [new("rest", 30)]) { Family = "resting" });
                    game.SupplyTarget(new("pantry", "bread", 1_000, 1));
                    game.SupplyTarget(new("bunk", "cot", 100, 1));
                    foreach (string p in new[] { "ada", "bob" })
                    {
                        game.BindActor(new(p, p, "person", Capabilities: ["witness"]));
                        game.AddNeed(new(p, "food", 60 + dice.Next(40)));
                        game.AddNeed(new(p, "rest", 60 + dice.Next(40)));
                    }
                    long now = 1;
                    var turns = new Dictionary<string, long>(StringComparer.Ordinal) { ["ada"] = 0, ["bob"] = 0 };
                    var inclRevs = new Dictionary<(string, string), int>();
                    for (int step = 0; step < 30; step++)
                    {
                        now += 1 + dice.Next(4);
                        string who = dice.Next(2) == 0 ? "ada" : "bob";
                        switch (dice.Next(5))
                        {
                            case 0:
                                string fam = dice.Next(2) == 0 ? "kitchen" : "resting";
                                int rev = inclRevs.GetValueOrDefault((who, fam)) + 1;
                                inclRevs[(who, fam)] = rev;
                                game.ChooseAction(new(who, ++turns[who], now, []));
                                game.SetInclination(new(who, fam, dice.Next(-20, 21), rev, now, "habit"));
                                break;
                            case 1:
                                game.ChooseAction(new(who, ++turns[who], now, []));
                                game.ReportNeedDelta(new($"tv6-{seed}", $"nd-{step}", who, "food", -dice.Next(1, 5), now, "host", "drift"));
                                break;
                            case 2:
                                var d = game.ChooseAction(new(who, ++turns[who], now, [new("pantry", 0), new("bunk", 0)]));
                                if (d.Intent != null)
                                    game.ResolveAction(new(who, d.Intent.IntentId, ++now, dice.Next(4) != 0));
                                break;
                            default:
                                game.Observe(new($"o-{step}", now, $"Note {step}.", [who], Kind: "note"));
                                break;
                        }
                        object[] obs =
                        [
                            game.ReadBehavior(new(who)),
                            game.InclinationStatus(new(who, ListenerId: who, AsOfTick: now)),
                            game.InspectActor(new(who, "world", AsOfTick: now)),
                            game.InspectActor(new(who, "actor", ObserverId: who == "ada" ? "bob" : "ada", AsOfTick: now))
                        ];
                        all.AppendData(JsonSerializer.SerializeToUtf8Bytes(obs, new JsonSerializerOptions
                        {
                            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                        }));
                    }
                    game.Save();
                }
                byte[] saved = File.ReadAllBytes(slot);
                all.AppendData(saved);
                bytes += saved.Length;
            }
            string actualHash = Convert.ToHexString(all.GetHashAndReset())[..16];
            if (bytes != expectedBytes || actualHash != expectedHash)
                throw new Exception(
                    $"Fixed v6 b35abd4 parity drift for {encoding ?? "plain"}: expected {expectedBytes}/{expectedHash}, got {bytes}/{actualHash}.");
        }
        Console.WriteLine("PASS TraitsParity (#436 Part 1a): zero-diff fixed v6 (b35abd4) parity across plain/br1/br2.");
    }
}
