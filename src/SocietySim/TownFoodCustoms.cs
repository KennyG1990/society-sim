namespace Brickward.CombinedLoad;

public sealed record PlazaMeal(int Ward, int Giver, int Requester, int GiverHunger, int HungerBefore, int HungerAfter,
    int Baseline, int Threshold, int Draw, long ExampleId, CityEvent Answer, CityEvent Response)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Given => Answer.Kind == "plaza_meal_given";
}
public sealed record FoodExample(PlazaMeal Meal, CityEvent Witness);
public sealed class FoodCustoms
{
    public bool ApplyLearning { get; set; }
    public int Started { get; init; }
    public required bool[] Carrying { get; init; }
    public required FoodExample?[] Examples { get; init; }
    public required CityEvent?[] LastAction { get; init; }
    public long Requests { get; set; }
    public long Given { get; set; }
    public long Changed { get; set; }
    public PlazaMeal? FirstGift { get; set; }
    public PlazaMeal? FirstChanged { get; set; }
}

public sealed partial class CitySimulation
{
    private FoodCustoms? Customs => Town.Social?.History?.FoodCustoms;

    public void SetFoodCustoms(string mode)
    {
        if (mode is not ("learn" or "observe") || Town.Culture==null || Town.Social?.History is not {} history || hasPartialAdvance)
            throw new ArgumentException("Use --food-customs learn|observe in a settled institutional town.");
        int count=residents.Length;
        history.FoodCustoms ??= new() { Started=tick, Carrying=new bool[count],
            Examples=new FoodExample?[count], LastAction=new CityEvent?[count] };
        history.FoodCustoms.ApplyLearning=mode=="learn";
    }

    private void PackForPlaza(int i)
    {
        // This flag locates the same purchased portion already charged to this person's pantry account.
        // Residents already travelling when the feature is enabled have no packed lunch on that trip.
        if (Customs is {} custom) custom.Carrying[i]=Town.Social!.Pantry[i]==1;
    }

    private bool FreeForMeal(int index,int ward) =>
        Academia?.Wards[ward].OccupiedUntil.GetValueOrDefault(index+1) is not int busy || busy<tick;

    private void RequestFoodAtPlaza(int arriving,int ward,TownCultureState plaza)
    {
        if (Customs is not {} custom) return;
        var social=Town.Social!;
        foreach (int neighborId in plaza.Present[ward])
        {
            int neighbor=neighborId-1;
            if (neighbor==arriving || social.PartnerId[arriving]==neighborId ||
                custom.Carrying[arriving]==custom.Carrying[neighbor] || !FreeForMeal(neighbor,ward)) continue;
            int giver=custom.Carrying[arriving] ? arriving : neighbor;
            int asker=giver==arriving ? neighbor : arriving;
            if (residents[asker].Hunger<HungerToAsk(asker)) continue;
            RespondAtPlaza(custom,social,plaza,ward,giver,asker);
            break;
        }
    }

    private void RespondAtPlaza(FoodCustoms custom,SocialLifeState social,TownCultureState plaza,int ward,int giver,int asker)
    {
        int own=residents[giver].Hunger, before=residents[asker].Hunger;
        int baseline=Math.Clamp(SharingPreference(giver)-own/2,5,90);
        var example=custom.Examples[giver]?.Witness;
        bool learned=custom.ApplyLearning && example is {} earlier && earlier.Tick<tick;
        int threshold=learned ? Math.Min(95,baseline+25) : baseline;
        int draw=(int)(SocialDraw(giver+1,asker+1,tick,4373)%100);
        bool given=draw<threshold;
        bool changed=given && draw>=baseline;
        if (given)
        {
            if (!custom.Carrying[giver] || social.Pantry[giver]!=1)
                throw new InvalidOperationException("Missing carried portion.");
            custom.Carrying[giver]=false;
            social.Pantry[giver]=0;
            Ate(asker + 1, 1, "shared at plaza");
            residents[asker]=residents[asker] with { Hunger=Math.Max(0,before-PortionRelief) };
            custom.Given++;
        }
        custom.Requests++;
        var answer=HouseholdNote(giver,given ? "plaza_meal_given" : "plaza_meal_kept",
            AnswerWords(asker+1,given,changed ? custom.Examples[giver] : null));
        var response=HouseholdNote(asker,given ? "plaza_meal_eaten" : "plaza_meal_refused",RequestWords(giver+1,given));
        custom.LastAction[giver]=answer;
        custom.LastAction[asker]=response;
        var meal=new PlazaMeal(ward,giver+1,asker+1,own,before,residents[asker].Hunger,baseline,threshold,draw,
            learned ? example!.Value.Id : 0,answer,response);
        if (!given) return;
        custom.FirstGift ??= meal;
        if (changed)
        {
            custom.Changed++;
            custom.FirstChanged ??= meal;
        }
        foreach (int witness in plaza.Present[ward])
        {
            int w=witness-1;
            if (w==giver || w==asker || custom.Examples[w]!=null || !FreeForMeal(w,ward)) continue;
            var note=HouseholdNote(w,"food_custom_seen",WitnessWords(meal));
            custom.Examples[w]=new(meal,note);
        }
    }

    private static string AnswerWords(int asker,bool given,FoodExample? cause)
    {
        string action=given ? $"I gave my packed food to resident {asker} at the plaza." :
            $"I kept my food when resident {asker} asked at the plaza.";
        return cause==null ? action : action+$" I remembered seeing resident {cause.Meal.Giver} share a meal at the ward {cause.Meal.Ward} plaza.";
    }

    private static string RequestWords(int giver,bool given) => given ?
        $"I asked resident {giver} for food and ate their portion." : $"I asked resident {giver} for food. They kept their portion.";

    private static string WitnessWords(PlazaMeal meal) =>
        $"I saw resident {meal.Giver} give a packed portion to resident {meal.Requester} at the ward {meal.Ward} plaza.";

    private IEnumerable<CityEvent> FoodCustomMemories(int index)
    {
        if (Customs is not {} custom) yield break;
        if (custom.Examples[index] is {} seen) yield return seen.Witness;
        if (custom.LastAction[index] is {} act) yield return act;
        foreach (var m in new[]{custom.FirstGift,custom.FirstChanged})
        {
            if (m?.Giver==index+1) yield return m.Answer;
            if (m?.Requester==index+1) yield return m.Response;
        }
    }

    public object? FoodCustomsReport()
    {
        if (Customs is not {} c) return null;
        var changed=c.FirstChanged;
        return new { c.Started, c.ApplyLearning, c.Requests, c.Given, refusals=c.Requests-c.Given,
            witnesses=c.Examples.Count(e=>e!=null), c.Changed, c.FirstGift, c.FirstChanged,
            exampleForFirstChange=changed==null ? null : c.Examples[changed.Giver-1], packedForPlaza=c.Carrying.Count(x=>x) };
    }
}
