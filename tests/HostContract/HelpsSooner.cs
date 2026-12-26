#nullable enable
using SocietySim.Hosting;

/// <summary>With nothing left, they compare when each thing they could do would help (#603).</summary>
internal static partial class PromisedOnceContract
{
    private static void HelpsSooner(string directory)
    {
        // Lunch is here in two ticks, and the bread is 28 ticks away. If it's next door, they eat it before lunch.
        foreach (int way in new[] { 28, 3 })
        {
            using var sooner = new Land(directory, 20, "home=stew barn=bread", $"home-barn:{way}");
            sooner.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", way == 3 ? 210 : 202, way == 3 ? 230 : 222).Set("food", 0);
            string life = sooner.To(235).Life(200);
            Require(sooner.Kept("lunch") != null && (way == 3 ? life.StartsWith("203>barn 203:snack") : life.StartsWith("202:eat")), $"Bread {way} away: {life}");
        }
        // The table is on fire. There's nothing to wait for.
        using (var fire = new Land(directory, 20, "home= inn=stew barn=bread", "home-inn:1 home-barn:28"))
        {
            fire.See("barn", "snack", "bread").See("inn", "eat", "stew").To(300).Promise("lunch", "eat", 303, 323, importance: 10).Set("food", 0);
            fire.Game.ReportHazard(new("fire", "site", 100, "fire", 300, 1_000, 1, "watch", ["inn"]));
            Require(fire.To(330).Life(300).StartsWith("328>barn"), $"The table is on fire: {fire.Life(300)}");
        }
        // Nobody admires them either. The show far away helps with both, and lunch only with one.
        using (var show = new Land(directory, 20, "home=stew barn=toy", "home-barn:28"))
        {
            Require(show.Game.DefineAction(new("show", 1, "toy", 1, 1, [new("food", 10), new("fame", 60)])).Applied, "Setup: a show.");
            show.See("barn", "play", "toy").To(200).Promise("lunch", "eat", 202, 222).Set("food", 0); show.Set("fame", 0);
            Require(show.To(230).Life(200).StartsWith("228>barn 228:show"), $"Two needs: {show.Life(200)}");
        }
    }

    // They set off for the bread because the stew is meant for later. By the time they get there they have nothing left, so the stew is free. But the bread is right here.
    private static void InFrontOfTheBread(string directory)
    {
        foreach (string promised in new[] { "stew", "both" })
        {
            using var front = new Land(directory, 20, "home=stew barn=bread", "home-barn:5");
            front.See("barn", "snack", "bread").To(100).Promise("lunch", "eat", 400, 420, 100, target: "stew").Set("food", 20);
            front.To(103).Set("food", 0);
            if (promised == "both") front.Promise("tea", "snack", 450, 460, 100, target: "bread");
            Require(front.To(108).Life(100).StartsWith("105>barn 105:snack"), $"Promised: {promised}. {front.Life(100)}");
        }
        // The bread is so far away that they'd be done with the stew long before. That's no reason to keep it for a lunch in 200 ticks.
        using (var far = new Land(directory, 20, "home=stew barn=bread", "home-barn:28"))
        {
            far.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", 400, 420, 100).Set("food", 0);
            Require(far.To(202).Life(200).StartsWith("200:eat") || far.Ada.Step?.ActionId == "eat", $"They eat what's here: {far.Life(200)}");
        }
        // Both are promised for later, and both are here. One of them is no reason not to touch the other.
        using var here = new Land(directory, 1, "home=stew,bread barn=", "home-barn:5");
        here.Promise("lunch", "eat", 400, 420, 100).Promise("tea", "snack", 450, 460, 100).To(100).Set("food", 0);
        Require(here.To(103).Life(100).StartsWith("100:"), $"They eat at once: {here.Life(100)}");
    }
}
