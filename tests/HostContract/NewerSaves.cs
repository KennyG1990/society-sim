#nullable enable
using System;
using System.IO;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>A save from a newer engine is not a broken one, and the message must say so. Otherwise somebody deletes a world that is fine (#479).</summary>
internal static class NewerSavesContract
{
    private const string Broken = "Invalid checkpoint content or encoding.";

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string slot = Path.Combine(root, $"newer-{encoding ?? "plain"}.sim");
            var manifest = new HostManifest(1, "newer", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };
            using (var game = EngineSession.Connect(manifest, slot))
            {
                game.DefineNeed(new("focus", 100, 1));
                game.DefineResource(new("tool", 100));
                game.DefineAction(new("craft", 1, "tool", 4, 4, [new("focus", 40)]));
                game.SupplyTarget(new("bench", "tool", 100, 1));
                game.SetupAutonomy(new([new("home", ["far"], []), new("far", ["home"], ["bench"])], Execution: "host"));
                foreach (string actor in new[] { "ada", "bob" })
                {
                    game.BindActor(new(actor, actor, "worker"));
                    game.AddNeed(new(actor, "focus", 40));
                    game.EnrollActor(new(actor, "home", 80));
                }
                game.AdvanceAutonomy(new(3, 64, 1));
                game.Save();
            }

            void Newer(string field, Action<JsonObject> edit) => SaveEdits.Refuse(manifest, slot, $"This save needs a newer engine (unknown field: {field}).", edit);
            void Wrong(Action<JsonObject> edit) => SaveEdits.Refuse(manifest, slot, Broken, edit);
            static JsonObject Autonomy(JsonObject save) => save["behavior"]!["autonomy"]!.AsObject();
            static JsonObject Bob(JsonObject save) => Autonomy(save)["minds"]![1]!.AsObject();

            // Wherever the new field is, and whatever it holds.
            Newer("weather", save => save["weather"] = "rain");
            Newer("weather", save => save["weather"] = null);
            Newer("behavior.autonomy.seasons", save => Autonomy(save)["seasons"] = new JsonObject { ["now"] = 3 });
            Newer("behavior.autonomy.minds[1].mood", save => Bob(save)["mood"] = new JsonArray(1, 2));
            Newer("behavior.autonomy.minds[1].step.pace", save => Bob(save)["step"]!["pace"] = 2);
            Newer("behavior.autonomy.seasons", save => { Autonomy(save)["seasons"] = 1; save["weather"] = "rain"; });

            // A name from the file can't fill the terminal or give it commands. A name that starts with $ keeps it.
            Newer("$season", save => save["$season"] = 1);
            Newer("['two?lines?[2J']", save => save["two\nlines\u001b[2J"] = 1);
            Newer("['a" + new string('b', 197) + "...", save => save["a" + new string('b', 100_000) + " "] = 1);

            // It can read the rest, but the rest breaks one of its rules. A newer engine can have other rules, so this isn't called broken.
            Newer("weather", save => { save["weather"] = "rain"; Bob(save)["turns"] = -1; });

            // What this engine does know can't be read.
            Wrong(save => save["behavior"] = "text");
            Wrong(save => save["world"] = null);
            Wrong(save => save.Remove("world"));
            Wrong(save => Bob(save)["due"] = "soon");
            Wrong(save => Bob(save).Remove("place"));
            // Then it doesn't matter whether there's a new field too, before it or after it.
            Wrong(save => { Autonomy(save)["seasons"] = 1; save["world"] = null; });
            Wrong(save => { Bob(save)["mood"] = 1; Bob(save).Remove("place"); });
            Wrong(save => { Autonomy(save)["minds"]![0]!["due"] = "soon"; Bob(save)["mood"] = 1; });

            // These say what is wrong as they did before.
            SaveEdits.Refuse(manifest, slot, "Invalid saved schedule.", save => Bob(save)["turns"] = -1);
            byte[] saved = File.ReadAllBytes(slot);
            void File_(string expected, byte[] content)
            {
                string copy = slot + ".copy";
                File.WriteAllBytes(copy, content);
                string answer = "opened";
                try { EngineSession.Connect(manifest, copy).Dispose(); }
                catch (InvalidDataException ex) { answer = ex.Message; }
                if (answer != expected) throw new Exception($"{encoding ?? "plain"}: expected '{expected}', got '{answer}'.");
            }
            File_("opened", saved);
            File_("Checkpoint checksum mismatch.", [.. saved[..^1], (byte)(saved[^1] ^ 1)]);
            File_("Unknown host checkpoint format.", [.. "SocietySim.Host/9\n"u8, .. saved[18..]]);
        }
        Console.WriteLine("PASS: NewerSaves (#479) a save from a newer engine names its unknown field, and a broken one is still called invalid.");
    }
}
