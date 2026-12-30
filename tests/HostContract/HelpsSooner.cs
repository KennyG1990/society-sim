#nullable enable
using System.Text.Json;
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
        // Lunch takes strength, and they get weaker all the time. Right now they'd have enough for it, but not any more when it opens. So they don't wait for it.
        foreach (int strength in new[] { 28, 29, 40 })
        {
            using var weak = new Land(directory, 20, "home=shift barn=bread", "home-barn:20", bread: 90);
            weak.Game.DefineNeed(new("strength", 100, 1)); weak.Game.AddNeed(new("ada", "strength", 100));
            Require(weak.Game.DefineAction(new("dine", 1, "shift", 1, 10, [new("food", 50), new("strength", -10)])).Applied, "Setup: a meal that takes strength.");
            weak.See("barn", "snack", "bread").To(200);
            weak.Promise("lunch", "dine", 209, 219).Set("food", 0); weak.Set("strength", strength);
            Require(weak.To(225).Life(200).StartsWith(strength == 28 ? "220>barn 220:snack" : "209:dine"), $"With {strength} strength left: {weak.Life(200)}");
        }
        // The same if there's nothing else to eat, or if the bread is promised as well, for much later. While they still can, they eat the meal right away. They'd leave it for nothing.
        foreach (string bread in new[] { "none", "for later", "for later and far" }) foreach (bool strong in new[] { false, true })
        {
            int takes = bread == "for later and far" ? 40 : 10, opens = 200 + takes - 1, strength = 2 * takes + (strong ? 20 : 8);
            using var weak = new Land(directory, 20, bread == "none" ? "home=shift barn=" : "home=shift barn=bread", $"home-barn:{(takes == 40 ? 45 : 20)}", bread: takes == 40 ? 40 : 90);
            weak.Game.DefineNeed(new("strength", 100, 1)); weak.Game.AddNeed(new("ada", "strength", 100));
            Require(weak.Game.DefineAction(new("dine", 1, "shift", 1, takes, [new("food", 50), new("strength", -10)])).Applied, "Setup: a meal that takes strength.");
            if (bread != "none") weak.See("barn", "snack", "bread");
            weak.To(200).Promise("lunch", "dine", opens, opens + takes);
            if (bread != "none") weak.Promise("tea", "snack", 2_000, 2_010);
            weak.Set("food", 0); weak.Set("strength", strength); weak.To(300);
            Require(weak.Life(200).StartsWith(strong ? takes == 40 ? "245>barn" : "209:dine" : "200:dine"), $"Bread {bread}, {strength} strength: {weak.Life(200)}");
        }
        // Dinner takes strength that they won't have any more by then, and there's lunch as well, and an order that takes long. They eat first, whichever it is, and don't begin with the order.
        foreach (bool ticket in new[] { false, true })
        {
            using var two = new Land(directory, 10, "home=stew,shift barn=bread", "home-barn:40", host: true, bread: 90);
            two.Game.DefineNeed(new("strength", 100, 1)); two.Game.AddNeed(new("ada", "strength", 100));
            Require(two.Game.DefineAction(new("dine", 1, "shift", 1, 10, [new("food", 50), new("strength", -10)])).Applied, "Setup: a dinner that takes strength.");
            two.See("barn", "snack", "bread").To(200);
            two.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 60)])); two.Game.ReportFacility(new("ada", "home", "guild", 1, 200, true, true, []));
            two.Promise("dinner", "dine", 209, 219, importance: 20).Promise("lunch", "eat", 205, 215, importance: 20).Set("food", 0); two.Set("strength", 28);
            if (ticket) two.Game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", 900, Importance: 30));
            else Require(two.Game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", 900, Importance: 30)), "Setup: an order.");
            two.To(300);
            Require(two.Zero <= 16, $"{(ticket ? "A ticket" : "An order")} and two meals: {two.Zero} ticks with nothing left, {two.Life(200)}");
        }
        // They'd be done with both at the same moment. So there's no reason to wait.
        foreach (int opens in new[] { 209, 208 })
        {
            using var tie = new Land(directory, 20, "home=stew barn=bread", "home-barn:28", bread: 90);
            tie.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", opens, opens + 20).Set("food", 0);
            Require(tie.To(240).Life(200).StartsWith(opens == 209 ? "228>barn 228:snack" : "208:eat"), $"Lunch at {opens}: {tie.Life(200)}");
        }
    }

    // While they wait for lunch, they don't begin anything that's worth less to them than lunch or than what they do without for it: no nap, no long sleep, and no work on an order.
    private static void NothingInBetween(string directory)
    {
        foreach (int opens in new[] { 201, 203 }) foreach (int rest in new[] { 60, 20 })
        {
            using var nap = new Land(directory, 4, "home=stew barn=bread", "home-barn:28", stew: 20, bread: 90);
            nap.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", opens, opens + 4, importance: 1).Set("food", 0); nap.Set("rest", rest);
            for (; nap.Now < opens; nap.To(nap.Now + 1)) Require(nap.Game.SustainedActivityStatus(new("ada")).Active.Length == 0, $"They lie down at {nap.Now}, and lunch is at {opens}.");
            Require(nap.To(opens + 5).Kept("lunch") == opens, $"Rest {rest}, lunch at {opens}: {nap.Life(200)}");
        }
        // They know of nothing else to eat. Lunch still counts for what it's worth itself.
        using (var only = new Land(directory, 4, "home=stew barn=", "home-barn:28"))
        {
            only.To(200).Promise("lunch", "eat", 203, 207, importance: 1).Set("food", 0); only.Set("rest", 60);
            for (; only.Now < 203; only.To(only.Now + 1)) Require(only.Game.SustainedActivityStatus(new("ada")).Active.Length == 0, $"They lie down at {only.Now}, and there's nothing but lunch.");
        }
        // Lunch is more important than a good dream. But once they dream that deeply, they can't get up for it, or only every ten ticks. If one of these moments is right when lunch opens, they do lie down.
        foreach (var (what, sleeps) in new[] { ("deep", false), ("light", false), ("short", true) })
        {
            using var deep = new Land(directory, 4, "home=stew barn=bread", "home-barn:28", stew: 20, bread: 90);
            deep.Game.DefineSustainedActivity(new(what, 1, "home", 1, what == "deep" ? 40 : 1, 200, [new("fun", 2)], Importance: 10, SafeInterruptInterval: what == "light" ? 10 : what == "short" ? 2 : 1, SafeToInterruptBeforeMin: what != "deep"));
            deep.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", 203, 207, importance: 20).Set("food", 0); deep.Set("fun", 20);
            deep.To(202);
            Require(deep.Game.SustainedActivityStatus(new("ada")).Active.Any(a => a.ActivityId == what) == sleeps, $"A {what} dream before lunch: {JsonSerializer.Serialize(deep.Game.SustainedActivityStatus(new("ada")).Active)}");
        }
        // An order at home that takes long. Lunch opens in two ticks. Only if the order is worth more than lunch and the bread do they begin with it. The same with a ticket.
        foreach (bool ticket in new[] { false, true }) foreach (int importance in new[] { 10, 30, 90 })
        {
            using var order = new Land(directory, 4, "home=stew barn=bread", "home-barn:28", host: true, stew: 20, bread: 90);
            order.See("barn", "snack", "bread").To(200);
            order.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 60)])); order.Game.ReportFacility(new("ada", "home", "guild", 1, 200, true, true, []));
            order.Promise("lunch", "eat", 202, 206, importance: 20).Set("food", 0);
            if (ticket) order.Game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", 900, Importance: importance));
            else Require(order.Game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", 900, Importance: importance)), "Setup: an order.");
            Require(order.To(207).Kept("lunch") == (importance == 90 ? null : 202), $"{(ticket ? "A ticket" : "An order")} of importance {importance}: {order.Life(200)}");
        }
        // Lunch opens in 15 ticks. An order that takes three and is due before that leaves time for it, here and next door. So does a loan they have to bring back there.
        foreach (string what in new[] { "an order at home", "an order next door", "a ticket at home", "a ticket that just fits in, at home", "a ticket next door", "a loan", "a ticket with a short and a long way to do it, at home", "a ticket that can also go to the barn, or be left at home" })
        {
            using var errand = new Land(directory, 20, "home=stew shed=shift barn=bread", "home-shed:1 home-barn:40", host: true, bread: 90);
            string at = what.EndsWith("at home") ? "home" : "shed";
            errand.See("barn", "snack", "bread").See("shed", "work", "shift").To(300);
            errand.Game.ReportFacility(new("ada", at, "guild", 1, 300, true, true, []));
            errand.Promise("lunch", "eat", 315, what.Contains("just") ? 335 : 337, importance: 100).Set("food", 0);
            if (what == "a loan")
            {
                errand.Game.BindActor(new("house", "house", "institution")); errand.Game.BindActor(new("keeper", "keeper", "person")); errand.Game.AddNeed(new("keeper", "pay", 100)); errand.Game.EnrollActor(new("keeper", "shed"));
                errand.Game.BorrowAsset(new("kit", "tool", "house", "house", "ada", "guild", "lent", 300, "home", "good", 304, [new AssetReturnSite("shed")], ["keeper"], Importance: 30));
            }
            else
            {
                // The work can also take a long way around, or the coat could go somewhere far away. Neither is a reason to leave the ticket.
                Operation[] around = what.Contains("a long way") ? [new("rip", "torn", "cut", 20), new("join", "cut", "whole", 20)] : [];
                errand.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", what.Contains("just") ? 14 : 3), .. around]));
                if (what.StartsWith("a ticket")) errand.Game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", at, "guild", what.Contains("just") ? 316 : 312, Importance: 30) { Endpoints = what.Contains("the barn") ? [new("home"), new("barn")] : null });
                else Require(errand.Game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", at, "guild", 312, Importance: 30)), "Setup: an order.");
            }
            errand.To(340);
            bool done = what == "a loan" ? errand.Game.AssetStatus(new("kit")).Assets.Single().HolderId != "ada" : errand.Game.OrderStatus(new("coat")).Status == "delivered";
            Require(done && errand.Kept("lunch") == 315, $"Lunch at 315 and {what}: {done}, lunch {errand.Kept("lunch")}, {JsonSerializer.Serialize(errand.Ada.LastResult)}");
        }
        // The order goes to an inn. They'd be done before lunch. But if it's time to leave again by the time they're there, or if they'd be back too late, they bring it there after lunch. The same with a ticket.
        foreach (bool ticket in new[] { false, true }) foreach (var (opens, spare) in new[] { (213, 20), (220, 20), (221, 0), (221, 2) })
        {
            bool goes = opens == 221 && spare == 2;
            using var far = new Land(directory, 40, "home=stew inn=toy barn=bread", "home-inn:10 home-barn:70", host: true, bread: 90);
            far.See("barn", "snack", "bread").See("inn", "play", "toy").To(200);
            far.Game.ReportFacility(new("ada", "inn", "guild", 1, 200, true, true, []));
            far.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 1)]));
            far.Promise("lunch", "eat", opens, opens + 40 + spare, importance: 100).Set("food", 0);
            if (ticket) far.Game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", "inn", "guild", 900, Importance: 30));
            else Require(far.Game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "inn", "guild", 900, Importance: 30)), "Setup: an order.");
            // Somebody else can still take the ticket.
            Require(far.To(205).Game.ShortageStatus(new(Status: "claimed")).Tickets.Length == (ticket && goes ? 1 : 0), $"A ticket for the inn, lunch at {opens}, {spare} to spare: {JsonSerializer.Serialize(far.Game.ShortageStatus(new(Status: null)))}");
            far.To(211);
            Require(far.Ada.Place == (goes ? "inn" : "home"), $"{(ticket ? "A ticket" : "An order")} for the inn, lunch at {opens}, {spare} to spare: {far.Life(200)}");
            far.To(400);
            Require(far.Kept("lunch") >= opens && far.Game.OrderStatus(new("coat")).Status == "delivered", $"{(ticket ? "A ticket" : "An order")} for the inn, lunch at {opens}, {spare} to spare: lunch {far.Kept("lunch")}, {far.Life(200)}");
        }
        // Until lunch opens, an order that's worth more to them than the food by itself doesn't make them turn around. They'd be back in time, so they go.
        // If lunch is open by the time they'd be there, the promise counts as well, so they wait for it. What they do without for lunch doesn't matter for that.
        foreach (bool ticket in new[] { false, true }) foreach (var (importance, better, opens) in new[] { (74, false, 213), (75, false, 213), (90, false, 213), (90, true, 213), (90, false, 209) })
        {
            using var worth = new Land(directory, 40, "home=stew inn=toy" + (better ? " shop=shift" : ""), "home-inn:10" + (better ? " home-shop:75" : ""), host: true);
            if (better) { Require(worth.Game.DefineAction(new("sweet", 1, "shift", 1, 1, [new("food", 100)])).Applied, "Setup: a sweet shop."); worth.See("shop", "work", "shift"); }
            worth.See("inn", "play", "toy").To(200);
            worth.Game.ReportFacility(new("ada", "inn", "guild", 1, 200, true, true, []));
            worth.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 1)]));
            worth.Promise("lunch", "eat", opens, opens + 60, importance: 100).Set("food", 0);
            if (ticket) worth.Game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", "inn", "guild", 215, Importance: importance));
            else Require(worth.Game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "inn", "guild", 215, Importance: importance)), "Setup: an order.");
            worth.To(270);
            Require(worth.Kept("lunch") >= opens && worth.Game.OrderStatus(new("coat")).Status == "delivered" == (importance >= 75 && opens == 213) && (opens == 213 || worth.Life(200).StartsWith("209:eat")), $"{(ticket ? "A ticket" : "An order")} of importance {importance} for the inn{(better ? ", and a sweet shop" : "")}, lunch at {opens}: lunch {worth.Kept("lunch")}, {worth.Game.OrderStatus(new("coat")).Status}, {worth.Life(200)}");
        }
        // Somebody has left the coat in the shed. They have to collect it there first, and there's time for all of it before lunch, or not if it's farther away and takes longer. It's the same if the ticket is theirs already, and if nobody has told them about the shed.
        foreach (string whose in new[] { "nobody's", "nobody's, not told", "theirs" }) foreach (var (way, work) in new[] { (1, 2), (5, 2), (6, 5) })
        {
            using var coat = new Land(directory, 20, "home=stew shed=toy", $"home-shed:{way}", host: true);
            var game = coat.Game;
            coat.See("shed", "play", "toy").To(200);
            LeftInTheShed(game, work, 230, told: !whose.EndsWith("not told"));
            coat.Promise("lunch", "eat", 215, 239, importance: 60).Set("food", 0);
            if (whose == "theirs") Require(game.ClaimShortageOrder(new("ticket", "ada", "guild", 3, 200)), "Setup: it's theirs.");
            for (bool heard = false; coat.Now < 215; coat.To(coat.Now + 1))
            {
                Require(way < 6 || coat.Now != 204 || coat.Ada.Step == null, $"The ticket is {whose}, and there isn't enough time for it: {JsonSerializer.Serialize(coat.Ada.Step)}");
                if (heard || coat.Now == 200 || game.ShortageStatus(new(Status: "claimed")).Tickets.Length == 0) continue;
                heard = true;
                if (whose.EndsWith("not told")) game.ReportFacility(new("ada", "shed", "guild", 1, coat.Now, true, true, []));
                game.ReportPickup(new("coat", "ada", "coat", 1, "torn", "shed", "guild", game.OrderStatus(new("coat")).Assignment, 1, 1, coat.Now, 1, "ready"));
            }
            coat.To(240);
            Require(game.OrderStatus(new("coat")).Status == "delivered" == (way < 6) && (way < 6 ? coat.Kept("lunch") >= 215 : coat.Life(200).StartsWith("215:eat")), $"The ticket is {whose}, the shed {way} away: {game.OrderStatus(new("coat")).Status}, lunch {coat.Kept("lunch")}, {coat.Life(200)}");
        }
        // They've promised to dance as well, and that's sooner. There's time for the order before lunch, but not before the dance. It's the same the other way round.
        foreach (bool first in new[] { true, false }) foreach (int work in new[] { 2, 8 })
        {
            using var two = new Land(directory, 20, "home=stew,shift shed=", "home-shed:1", host: true);
            Require(two.Game.DefineAction(new("dance", 1, "shift", 1, 20, [new("fun", 70)])).Applied, "Setup: a dance.");
            two.To(200).Promise("dance", "dance", first ? 205 : 218, first ? 225 : 238, importance: 30).Promise("lunch", "eat", first ? 218 : 205, first ? 238 : 225, importance: 100).Set("food", 0); two.Set("fun", 0);
            two.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", work)])); two.Game.ReportFacility(new("ada", "home", "guild", 1, 200, true, true, []));
            Require(two.Game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", 900, Importance: 40)), "Setup: an order.");
            Require(two.To(230).Life(200).StartsWith(first ? "205:dance" : "205:eat") && two.Game.OrderStatus(new("coat")).Status == "delivered" == (work == 2), $"An order of {work} ticks, and a dance and lunch, the dance first: {first}. {two.Life(200)}, {two.Game.OrderStatus(new("coat")).Status}");
        }
        // They're worn out as well. A bed is just as good as lunch then, even if they sleep through it.
        using (var worn = new Land(directory, 20, "home=stew bedroom=shift barn=bread", "home-bedroom:1 home-barn:28", bread: 90))
        {
            worn.Game.DefineSustainedActivity(new("doze", 1, "bedroom", 1, 1, 200, [new("fun", 2)], Importance: 50));
            worn.See("barn", "snack", "bread").See("bedroom", "work", "shift").To(300).Promise("lunch", "eat", 306, 326).Set("food", 0); worn.Set("fun", 0);
            Require(worn.To(303).Game.SustainedActivityStatus(new("ada")).Active.Any(a => a.ActivityId == "doze"), $"With nothing left in two ways: {worn.Life(300)}");
        }
        // The bed is four ticks away, and nobody gets up from it within ten. That counts from when they lie down. And they don't go there if they'd have to leave again at once.
        // If they've promised to dance as well, and that's sooner, it counts for the bed, too.
        foreach (var (opens, least, spare, dance, goes) in new[] { (312, 10, 5, false, false), (312, 10, 6, false, true), (312, 10, 6, true, false), (308, 1, 7, false, false), (309, 1, 7, false, true) })
        {
            using var firm = new Land(directory, 20, "home=stew,bed bedroom=shift barn=bread", "home-bedroom:4 home-barn:40", bread: 90);
            firm.Game.DefineSustainedActivity(new("doze", 1, "bedroom", 1, least, 200, [new("fun", 2)], Importance: 50, SafeToInterruptBeforeMin: least == 1));
            firm.See("barn", "snack", "bread").See("bedroom", "work", "shift").To(300).Promise("lunch", "eat", opens, opens + 20 + spare).Set("food", 0); firm.Set("fun", 20);
            if (dance) { Require(firm.Game.DefineAction(new("dance", 1, "bed", 1, 20, [new("fame", 40)])).Applied, "Setup: a dance."); firm.Promise("dance", "dance", 308, 328).Set("fame", 0); }
            Require(firm.To(opens).Life(300).StartsWith(goes ? "304>bedroom" : dance ? "308:dance" : $"{opens}:eat"), $"The bed is four ticks away, a dance: {dance}, lunch at {opens}, {spare} to spare: {firm.Life(300)}");
        }
        // They'd sleep through lunch, so they don't go to bed. Then the bed doesn't keep them from a ticket either.
        using (var awake = new Land(directory, 20, "home=stew bedroom=shift barn=bread", "home-bedroom:4 home-barn:40", host: true, bread: 90))
        {
            awake.Game.DefineSustainedActivity(new("doze", 1, "bedroom", 1, 10, 200, [new("fun", 2)], Importance: 50));
            awake.See("barn", "snack", "bread").See("bedroom", "work", "shift").To(300);
            awake.Game.ReportFacility(new("ada", "home", "guild", 1, 300, true, true, [])); awake.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 3)]));
            awake.Promise("lunch", "eat", 312, 337).Set("food", 0); awake.Set("fun", 20);
            awake.Game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", 310, Importance: 10));
            Require(awake.To(312).Game.OrderStatus(new("coat")).Status == "delivered", $"A ticket instead of the bed: {JsonSerializer.Serialize(awake.Game.ShortageStatus(new(Status: null)))} {awake.Life(300)}");
        }
        // The bed is next door. If they'd be back at the table too late, they don't lie down. Otherwise they do, also if lunch is just as important as the nap.
        foreach (int spare in new[] { 0, 3 })
        {
            using var next = new Land(directory, 20, "home=stew bedroom= barn=bread", "home-bedroom:1 home-barn:28", bread: 90);
            next.Game.DefineSustainedActivity(new("doze", 1, "bedroom", 1, 1, 200, [new("fun", 2)], Importance: 50));
            next.See("barn", "snack", "bread").To(300).Promise("lunch", "eat", 306, 326 + spare).Set("food", 0); next.Set("fun", 20);
            bool dozes = false;
            for (; next.Now < 306; next.To(next.Now + 1)) dozes |= next.Game.SustainedActivityStatus(new("ada")).Active.Any(a => a.ActivityId == "doze");
            Require(dozes == (spare > 0), $"The bed is next door, {spare} ticks to spare. They lie down: {dozes}. {next.Life(300)}");
        }
        // The bread is promised as well, for much later. It still counts as what they do without.
        using (var later = new Land(directory, 2, "home=stew,bed barn=bread", "home-barn:28", stew: 20, bread: 90))
        {
            later.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", 201, 203, importance: 1).Promise("tea", "snack", 2_000, 2_010).Set("food", 0); later.Set("rest", 20);
            Require(later.To(210).Kept("lunch") == 201, $"Tea much later: {later.Life(200)}");
        }
        // Bread nearby comes before lunch, however far they'd have to go for what's promised for later. So lunch isn't worth any more than the stew, and they take the bread.
        using var near = new Land(directory, 2, "home= barn=bread inn=stew hall=toy", "home-barn:3 home-inn:30 home-hall:40", stew: 20, bread: 30);
        Require(near.Game.DefineAction(new("feast2", 1, "toy", 1, 1, [new("food", 90)])).Applied, "Setup: a feast.");
        near.See("barn", "snack", "bread").See("inn", "eat", "stew").See("hall", "play", "toy").To(600).Promise("lunch", "eat", 590, 900, importance: 1).Promise("feast", "feast2", 3_000, 3_010).Set("food", 0);
        Require(near.To(604).Life(600).StartsWith("603>barn 603:snack"), $"Bread nearby: {near.Life(600)}");
        // The same if the bread is promised for much later, too.
        using var both = new Land(directory, 2, "home= barn=bread inn=stew hall=toy", "home-barn:3 home-inn:30 home-hall:40", stew: 20, bread: 30);
        Require(both.Game.DefineAction(new("feast2", 1, "toy", 1, 1, [new("food", 90)])).Applied, "Setup: a feast.");
        both.See("barn", "snack", "bread").See("inn", "eat", "stew").See("hall", "play", "toy").To(600).Promise("lunch", "eat", 590, 900, importance: 1).Promise("tea", "snack", 2_900, 2_910).Promise("feast", "feast2", 3_000, 3_010).Set("food", 0);
        Require(both.To(604).Life(600).StartsWith("603>barn 603:snack"), $"Bread nearby, for tea: {both.Life(600)}");
    }

    // Somebody has begun with a ticket, left the coat in the shed and gone. Whoever takes the ticket now has to collect it there and bring it home when it's done.
    private static void LeftInTheShed(EngineSession game, int work, long due, bool told, int importance = 30)
    {
        long now = game.ReadAutonomy(new()).Tick;
        game.BindActor(new("keeper", "keeper", "person")); game.AddNeed(new("keeper", "pay", 100)); game.EnrollActor(new("keeper", "shed"));
        game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", work)]));
        foreach (var (who, at) in new[] { ("keeper", "shed"), ("ada", "home"), ("ada", "shed") }) if (told || (who, at) != ("ada", "shed")) game.ReportFacility(new(who, at, "guild", 1, now, true, true, []));
        game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", due, Importance: importance)); game.ClaimShortageOrder(new("ticket", "keeper", "guild", 1, now));
        Require(game.DepositOrder(new("coat", "keeper", "coat", 1, "torn", "shed", "guild", game.OrderStatus(new("coat")).Assignment, 1, now, now + 1, 1)), "Setup: the coat is in the shed.");
        game.ReleaseShortageOrder(new("ticket", "keeper", "guild", 2, now, "left", SiteId: "shed", DepositRevision: 1)); game.RetireActor(new("land", "gone", "keeper", 1, 0, now, "retired"));
    }

    // They're asleep when lunch opens. They could also dance right here, and that's worth more to them than the stew. But lunch is what they've waited for instead of the bread far away, so they get up for it.
    // An order doesn't wake them just before that. It does if it's worth more, if it leaves time for lunch, or if they'd sleep through lunch anyway. How long they have to sleep counts from when they lay down.
    private static void GetsUpForLunch(string directory)
    {
        foreach (var (what, importance, order, work, least, up) in new[] { ("a dance", 50, 0, 0, 1, "212 obligation"), ("an order", 60, 50, 60, 1, "212 obligation"), ("an order", 60, 100, 60, 1, "210 order"), ("an order", 20, 50, 60, 1, "210 order"),
            ("an order", 60, 50, 1, 1, "210 order"), ("an order", 60, 50, 60, 8, "212 obligation") })
        {
            using var asleep = new Land(directory, 4, "home=stew,toy barn=bread", "home-barn:28", host: what == "an order", stew: 20, bread: 90, nap: least);
            asleep.See("barn", "snack", "bread").To(200).Set("rest", 5);
            if (what == "a dance") Require(asleep.Game.DefineAction(new("dance", 1, "toy", 1, 1, [new("fun", 70)])).Applied, "Setup: a dance.");
            string nap = "", ended = "";
            for (int reports = 0; asleep.Now < 230 && ended == ""; asleep.To(asleep.Now + 1))
            {
                if (asleep.Now == 210)
                {
                    asleep.Promise("lunch", "eat", 212, 216, importance: importance).Set("food", 0);
                    if (what == "a dance") asleep.Set("fun", 0);
                    else
                    {
                        asleep.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", work)])); asleep.Game.ReportFacility(new("ada", "home", "guild", 1, 210, true, true, []));
                        Require(asleep.Game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", 900, Importance: order)), "Setup: an order.");
                    }
                }
                if (asleep.Game.SustainedActivityStatus(new("ada")).Active is not [var now]) continue;
                bool begins = now.OccurrenceId != nap;
                nap = now.OccurrenceId;
                var said = asleep.Game.ReportSustainedActivity(new("land", $"nap{reports++}", "ada", nap, "nap", begins ? "entered" : "occupied", asleep.Now, Elapsed: begins ? 0 : now.ObservedElapsed + 1));
                if (said.Decision == "endEarly") ended = $"{asleep.Now} {said.Reason}";
            }
            Require(ended == up, $"Asleep, {what} of {work} ticks, lunch of importance {importance}, at least {least}: up at {ended}. {asleep.Life(200)}");
        }
        // The same if they have to collect the goods for the order first. That's next door, and there's enough time for all of it, or not. Or there is before lunch, but not before the dance that they've promised as well.
        foreach (var (work, dance) in new[] { (2, false), (60, false), (2, true) })
        {
            using var goods = new Land(directory, 20, "home=stew,shift shed=toy barn=bread", "home-shed:1 home-barn:60", host: true, stew: 20, bread: 90);
            goods.See("barn", "snack", "bread").See("shed", "play", "toy").To(200);
            LeftInTheShed(goods.Game, work, 900, told: true, importance: 50);
            Require(goods.Game.ClaimShortageOrder(new("ticket", "ada", "guild", 3, 200)), "Setup: it's theirs.");
            goods.Set("rest", 5);
            string nap = "", ended = "";
            for (int reports = 0; goods.Now < 240 && ended == ""; goods.To(goods.Now + 1))
            {
                if (goods.Now == 210)
                {
                    goods.Promise("lunch", "eat", 225, 245, importance: 60).Set("food", 0);
                    if (dance)
                    {
                        Require(goods.Game.DefineAction(new("dance", 1, "shift", 1, 20, [new("fame", 10)])).Applied, "Setup: a dance.");
                        goods.Promise("dance", "dance", 214, 234, importance: 50).Set("fame", 0);
                    }
                    goods.Game.ReportPickup(new("coat", "ada", "coat", 1, "torn", "shed", "guild", goods.Game.OrderStatus(new("coat")).Assignment, 1, 1, 210, 1, "ready"));
                }
                if (goods.Game.SustainedActivityStatus(new("ada")).Active is not [var now]) continue;
                bool begins = now.OccurrenceId != nap;
                nap = now.OccurrenceId;
                var said = goods.Game.ReportSustainedActivity(new("land", $"nap{reports++}", "ada", nap, "nap", begins ? "entered" : "occupied", goods.Now, Elapsed: begins ? 0 : now.ObservedElapsed + 1));
                if (said.Decision == "endEarly") ended = $"{goods.Now} {said.Reason}";
            }
            Require(ended == (dance ? "214 obligation" : work == 2 ? "210 order" : "225 obligation"), $"Asleep, a dance: {dance}, and {work} ticks of work on what they have to collect: up at {ended}. {goods.Life(200)}");
        }
        // #658: Work that somebody has already begun counts as done when a shortage ticket is checked against lunch (`LeastWork`: b.OperationProgress != null).
        {
            using var prog = new Land(directory, 20, "home=stew,shift barn=bread", "home-barn:60", host: true, stew: 20, bread: 90);
            prog.See("barn", "snack", "bread").To(200);
            prog.Game.BindActor(new("keeper", "keeper", "person"));
            prog.Game.AddNeed(new("keeper", "pay", 100));
            prog.Game.EnrollActor(new("keeper", "home"));
            prog.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 20) { Resumable = true }, new("patch", "torn2", "whole", 20)]));
            prog.Game.ReportFacility(new("keeper", "home", "guild", 1, 200, true, true, []));
            prog.Game.ReportFacility(new("ada", "home", "guild", 1, 200, true, true, []));
            prog.Game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", 260, Importance: 50));
            Require(prog.Game.ClaimShortageOrder(new("ticket", "keeper", "guild", 1, 200)), "Setup: keeper claims ticket.");
            prog.Game.AdvanceAutonomy(new(201, 512, prog.Game.ReadAutonomy(new()).Batch + 1));
            var kStep = prog.Game.ReadAutonomy(new("keeper")).Actor!.Step!;
            Require(kStep.Purpose == "operate", $"Setup: keeper starts sewing, got {kStep}.");
            long kIdRev = prog.Game.ResolveActor(new(ActorId: "keeper"))!.Revision;
            Require(prog.Game.CheckpointOperation(new("keeper", "coat", "coat", "guild", 0, kIdRev, kStep.Token, "half",
                201, "home", "guild", "mending", 1, "sew", 90, 2, "torn2", "break")) != null, "Setup: checkpoint coat.");
            Require(prog.Game.ContinueOperation(new("keeper", "coat", "guild", 0, "half", "resume", 201)), "Setup: resume coat.");
            Require(prog.Game.ReleaseShortageOrder(new("ticket", "keeper", "guild", 2, 201, "handoff", SiteId: "home")), "Setup: keeper hands off coat.");
            prog.Game.RetireActor(new("land", "ret-k", "keeper", kIdRev, 0, 201, "done"));

            prog.Promise("lunch", "eat", 210, 230, importance: 80).Set("food", 0);
            for (; prog.Now < 210;)
            {
                long nextTick = prog.Now + 1;
                prog.Game.AdvanceAutonomy(new(nextTick, 512, prog.Game.ReadAutonomy(new()).Batch + 1));
                if (prog.Ada is { Waiting: true, Step: { } aStep })
                {
                    prog.Game.RespondAutonomy(new("ada", aStep.Token, true)
                    {
                        Work = aStep.Work is { } aw ? new(aw.OrderId, aw.SubjectId, aw.Quantity, aw.Output, prog.Ada.Place, "guild") : null
                    });
                }
            }
            Require(prog.Game.OrderStatus(new("coat")).Status == "delivered",
                $"Resumable ticket with 2 remaining ticks must deliver before lunch opens at 210: order={prog.Game.OrderStatus(new("coat")).Status}, life={prog.Life(200)}.");
            for (; prog.Now < 235;)
            {
                long nextTick = prog.Now + 1;
                prog.Game.AdvanceAutonomy(new(nextTick, 512, prog.Game.ReadAutonomy(new()).Batch + 1));
                if (prog.Ada is { Waiting: true, Step: { } aStep })
                {
                    prog.Game.RespondAutonomy(new("ada", aStep.Token, true)
                    {
                        Work = aStep.Work is { } aw ? new(aw.OrderId, aw.SubjectId, aw.Quantity, aw.Output, prog.Ada.Place, "guild") : null
                    });
                }
            }
            Require(prog.Kept("lunch") == 210,
                $"Lunch at 210 should still be kept after early resumable coat: lunch={prog.Kept("lunch")}, life={prog.Life(200)}.");
        }
        // #658: Somebody asleep who would sleep through the top promised meal still waits for another one they can reach (`EvaluateSustainedOccupancy`).
        foreach (int orderImp in new[] { 80, 60 })
        {
            using var twoMeals = new Land(directory, 20, "home=stew,shift barn=bread", "home-barn:60", host: true, stew: 10, bread: 1, nap: 20);
            Require(twoMeals.Game.DefineAction(new("dance", 1, "shift", 1, 20, [new("fame", 25)])).Applied, "Setup: a dance.");
            twoMeals.See("barn", "snack", "bread").To(200);
            twoMeals.Set("rest", 5);
            twoMeals.Game.AdvanceAutonomy(new(twoMeals.Now, 512, twoMeals.Game.ReadAutonomy(new()).Batch + 1));
            string nap = "", ended = "";
            long? lies = null;
            bool ordered = false;
            for (int reports = 0; twoMeals.Now < 260 && ended == ""; twoMeals.To(twoMeals.Now + 1))
            {
                if (twoMeals.Game.SustainedActivityStatus(new("ada")).Active is not [var now]) continue;
                bool begins = now.OccurrenceId != nap;
                nap = now.OccurrenceId;
                lies ??= now.StartedAt;
                if (!ordered && twoMeals.Now == lies.Value + 10)
                {
                    ordered = true;
                    twoMeals.Promise("party", "dance", lies.Value + 23, lies.Value + 43, importance: 49).Set("fame", 0);
                    twoMeals.Promise("lunch", "eat", lies.Value + 25, lies.Value + 45, importance: 50).Set("food", 0);
                    twoMeals.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 25)]));
                    twoMeals.Game.ReportFacility(new("ada", "home", "guild", 1, twoMeals.Now, true, true, []));
                    Require(twoMeals.Game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", 900, Importance: orderImp)), "Setup coat order.");
                }
                var said = twoMeals.Game.ReportSustainedActivity(new("land", $"nap{reports++}", "ada", nap, "nap",
                    begins ? "entered" : "occupied", twoMeals.Now, Elapsed: begins ? 0 : now.ObservedElapsed + 1));
                if (said.Decision == "endEarly") ended = $"{twoMeals.Now} {said.Reason}";
            }
            string expected = orderImp == 80 ? $"{lies + 20} order" : $"{lies + 25} obligation";
            Require(ended == expected, $"Asleep with slept-through party and reachable lunch, orderImp={orderImp}: expected '{expected}', got '{ended}'. {twoMeals.Life(200)}");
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
        foreach (int fire in new[] { 1, 20, 55 })
        {
            // Her promise counts as well. So she goes there through a fire that the stew alone isn't worth to her.
            using var hot = new Land(directory, 20, "home= inn=stew barn=bread", "home-inn:1 home-barn:28");
            hot.See("barn", "snack", "bread").See("inn", "eat", "stew").To(300).Promise("lunch", "eat", 303, 323, importance: 60).Set("food", 0);
            hot.Game.ReportHazard(new("fire", "site", fire, "fire", 300, 1_000, 1, "watch", ["inn"]));
            Require(hot.To(330).Kept("lunch") == 303, $"A fire of {fire} at the table: {hot.Life(300)}");
            if (fire == 55) continue;
            using var near = new Land(directory, 20, "home= inn=stew barn=bread", "home-inn:5 home-barn:4");
            near.See("barn", "snack", "bread").See("inn", "eat", "stew").To(300).Promise("lunch", "eat", 600, 620).Set("food", 0);
            near.Game.ReportHazard(new("fire", "site", fire, "fire", 300, 1_000, 1, "watch", ["barn"]));
            Require(near.To(310).Life(300).StartsWith("304>barn 304:snack"), $"A fire of {fire} where the bread is: {near.Life(300)}");
        }
        // The table is open, but on fire. So they don't stay for it.
        using (var burns = new Land(directory, 20, "home= inn=stew barn=bread", "home-inn:1 home-barn:28"))
        {
            burns.See("barn", "snack", "bread").See("inn", "eat", "stew").To(300).Promise("lunch", "eat", 300, 330, importance: 10).Set("food", 0);
            burns.Game.ReportHazard(new("fire", "site", 100, "fire", 300, 1_000, 1, "watch", ["inn"]));
            Require(burns.To(332).Life(300).StartsWith("328>barn 328:snack"), $"An open table on fire: {burns.Life(300)}");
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
            front.See("barn", "snack", "bread").To(100).Promise("lunch", "eat", 400, 420, importance: 100, target: "stew").Set("food", 20);
            front.To(103).Set("food", 0);
            if (promised == "both") front.Promise("tea", "snack", 450, 460, importance: 100, target: "bread");
            Require(front.To(108).Life(100).StartsWith("105>barn 105:snack"), $"Promised: {promised}. {front.Life(100)}");
        }
        // The bread is so far away that they'd be done with the stew long before. That's no reason to keep it for a lunch in 200 ticks.
        using (var far = new Land(directory, 20, "home=stew barn=bread", "home-barn:28"))
        {
            far.See("barn", "snack", "bread").To(200).Promise("lunch", "eat", 400, 420, importance: 100).Set("food", 0);
            Require(far.To(202).Life(200).StartsWith("200:eat") || far.Ada.Step?.ActionId == "eat", $"They eat what's here: {far.Life(200)}");
        }
        // Both are promised for later, and both are here. One of them is no reason not to touch the other.
        using var here = new Land(directory, 1, "home=stew,bread barn=", "home-barn:5");
        here.Promise("lunch", "eat", 400, 420, importance: 100).Promise("tea", "snack", 450, 460, importance: 100).To(100).Set("food", 0);
        Require(here.To(103).Life(100).StartsWith("100:"), $"They eat at once: {here.Life(100)}");
    }
}
