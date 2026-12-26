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

    // Lunch gives less than the bread, but they're done with it sooner. They wait for it and then they eat it, whatever else there is to do. Before, they waited and then left for the bread.
    private static void EatsWhatTheyWaitedFor(string directory)
    {
        foreach (var (stew, meal, opens, importance) in new[] { (20, 20, 215, 50), (20, 20, 219, 10), (50, 20, 215, 10), (40, 20, 215, 10) })
        {
            using var lunch = new Land(directory, meal, "home=stew barn=bread", "home-barn:40", stew: stew, bread: 90);
            lunch.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", opens, opens + meal, importance: importance).Set("food", 0);
            Require(lunch.To(300).Kept("lunch") == opens && lunch.Life(200).StartsWith($"{opens}:eat"), $"Lunch gives {stew} and opens at {opens}, importance {importance}: {lunch.Life(200)}");
        }
        // It opens in one tick, and there's a bed right here.
        foreach (int rest in new[] { 74, 40, 20 })
        {
            using var bed = new Land(directory, 2, "home=stew,bed barn=bread", "home-barn:28", stew: 20, bread: 90);
            bed.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", 201, 203, importance: 1).Set("food", 0); bed.Set("rest", rest);
            Require(bed.To(250).Life(200).StartsWith("201:eat"), $"Rest {rest}: {bed.Life(200)}");
        }
        // They've promised both, and both tables are open. The one where they're done first comes first, even if it's farther away.
        using (var both = new Land(directory, 20, "home=stew barn=bread shop=toy", "home-barn:3 home-shop:40", stew: 20, bread: 20))
        {
            Require(both.Game.DefineAction(new("sweet", 1, "toy", 1, 1, [new("food", 90)])).Applied, "Setup: a sweet shop.");
            both.See("barn", "snack", "bread").See("shop", "play", "toy").To(300).Promise("tea", "eat", 300, 330, importance: 1).Promise("lunch", "snack", 300, 330, importance: 1).Set("food", 0);
            Require(both.To(310).Life(300).StartsWith("303>barn 303:snack"), $"Both are open: {both.Life(300)}");
        }
        // They'd only get to the table when it's too late.
        using (var late = new Land(directory, 20, "home= inn=stew barn=bread", "home-inn:5 home-barn:23", bread: 90))
        {
            late.See("barn", "snack", "bread").See("inn", "eat", "stew").To(300).Promise("lunch", "eat", 302, 322).Set("food", 0);
            late.To(330);
            Require(late.Zero <= 24, $"Too late for lunch: {late.Zero} ticks with nothing, {late.Life(300)}");
        }
        // They'd be done with both at the same moment. So there's no reason to wait.
        foreach (int opens in new[] { 209, 208 })
        {
            using var tie = new Land(directory, 20, "home=stew barn=bread", "home-barn:28", bread: 90);
            tie.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", opens, opens + 20).Set("food", 0);
            Require(tie.To(240).Life(200).StartsWith(opens == 209 ? "228>barn 228:snack" : "208:eat"), $"Lunch at {opens}: {tie.Life(200)}");
        }
    }

    // Whatever kind of lunch it is, and whatever else the bread is good for: with nothing left to eat, they wait for what helps first.
    private static void AnyKindOfLunch(string directory)
    {
        foreach (int fun in new[] { 100, 50, 1 })
        {
            using var side = new Land(directory, 20, "home=stew barn=bread", "home-barn:28", fun: 30);
            side.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", 202, 222).Set("food", 0); side.Set("fun", fun);
            Require(side.To(235).Life(200).StartsWith("202:eat"), $"The bread is fun as well, and fun is at {fun}: {side.Life(200)}");
        }
        // There's a small fire at the table, but lunch is worth far more than that. The same goes for the bread.
        foreach (int fire in new[] { 1, 20 })
        {
            using var hot = new Land(directory, 20, "home= inn=stew barn=bread", "home-inn:1 home-barn:28");
            hot.See("barn", "snack", "bread").See("inn", "eat", "stew").To(300).Promise("lunch", "eat", 303, 323, importance: 60).Set("food", 0);
            hot.Game.ReportHazard(new("fire", "site", fire, "fire", 300, 1_000, 1, "watch", ["inn"]));
            Require(hot.To(330).Kept("lunch") == 303, $"A fire of {fire} at the table: {hot.Life(300)}");
            using var near = new Land(directory, 20, "home= inn=stew barn=bread", "home-inn:5 home-barn:4");
            near.See("barn", "snack", "bread").See("inn", "eat", "stew").To(300).Promise("lunch", "eat", 600, 620).Set("food", 0);
            near.Game.ReportHazard(new("fire", "site", fire, "fire", 300, 1_000, 1, "watch", ["barn"]));
            Require(near.To(310).Life(300).StartsWith("304>barn 304:snack"), $"A fire of {fire} where the bread is: {near.Life(300)}");
        }
        // Somebody has agreed to have lunch with them.
        using var agreed = new Land(directory, 20, "home=roast barn=bread", "home-barn:28");
        agreed.See("barn", "snack", "bread").To(200).Set("food", 0);
        agreed.Game.BindActor(new("bob", "bob", "person")); agreed.Game.AddNeed(new("bob", "food", 100)); agreed.Game.EnrollActor(new("bob", "home"));
        agreed.Game.SubmitOffer(new("deal", 1, "ada", "bob", "office", agreed.Now + 2, [new("t", "feast", 1, "roast", 202, 222)]));
        var answer = agreed.Game.ConsiderOffer(new("deal", 1, "ada", "office"));
        Require(answer.Token != null && agreed.Game.AuthorizeOffer(new("deal", 1, "ada", "office", answer.TermId!, answer.Token, true)), $"Setup: {answer.Reason}");
        Require(agreed.To(235).Life(200).StartsWith("202:feast"), $"Agreed: {agreed.Life(200)}");
    }

    // A small meal here and a big one next door, both promised for much later. They don't live on the small one. If it gives as much for the time it takes, they take it.
    private static void SmallAndBig(string directory)
    {
        foreach (var (stew, way) in new[] { (15, 1), (20, 3), (95, 2) })
        {
            using var two = new Land(directory, 1, "home=stew barn=bread", $"home-barn:{way}", stew: stew, bread: 100);
            two.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", 1_200, 1_201).Promise("tea", "snack", 1_300, 1_301).Set("food", 0);
            string life = two.To(210).Life(200);
            Require(life.StartsWith(stew == 95 ? "200:eat" : $"{200 + way}>barn {200 + way}:snack"), $"{stew} here, 100 in {way}: {life}");
        }
        // The bread isn't promised, and it's as far as the stew. So neither of them is sooner, and the better one wins.
        using var tie = new Land(directory, 1, "home= inn=stew barn=bread", "home-inn:4 home-barn:4");
        tie.See("barn", "snack", "bread").See("inn", "eat", "stew").To(300).Promise("lunch", "eat", 900, 901).Set("food", 0);
        Require(tie.To(306).Life(300).StartsWith("304>inn 304:eat"), $"Both are as far: {tie.Life(300)}");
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
