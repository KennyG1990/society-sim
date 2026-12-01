namespace Brickward.CombinedLoad;

public sealed record FamilyShopResult(int Shop,CityEvent Checkout,long Wallet,long Paid,long Bought,long ChildPortions);
public sealed record FamilyShoppingGrant(MissedChildMeal Earlier,MissedChildMeal Later,int Home,long Quote,long Amount,
    long GiverBefore,long GiverAfter,long ShopperBefore,long ShopperAfter,CityEvent Giver,CityEvent Shopper,FamilyShopResult? Next);

public sealed partial class CitySimulation
{
    private void OfferShoppingMoney(CityChild child)
    {
        int shopper=child.With-1, giver=(child.With==child.Parent?child.OtherParent:child.Parent)-1;
        if (GuardianFood?.ContributionsFrom==null || !AtBreakfast(shopper) || !AtBreakfast(giver) ||
            residents[shopper].Home!=residents[giver].Home || RecallUnfedChild(shopper,child) is not {} row ||
            row.LatestGrant is {Next:null} || row.LatestGrant?.Later.Checkout.Id==row.Latest!.Checkout.Id) return;
        long quote=GroceryPrice(row.Latest!.Shop);
        long available=residents[shopper].Cash, budget=residents[giver].Cash;
        if (available>=quote || budget-quote<quote-available) return;
        long amount=Math.Min(2*quote-available,budget-quote);
        int willingness=Math.Clamp(SharingPreference(giver)+(child.Hunger-residents[giver].Hunger)/2+
            Town.Social!.Trust[giver]*4,0,95);
        if (DailyDraw(giver,tick/DayMinutes,8669)>=willingness) return;
        residents[giver]=residents[giver] with {Cash=budget-amount};
        residents[shopper]=residents[shopper] with {Cash=available+amount};
        var give=HouseholdNote(giver,"family_shopping_contribution",
            $"At home I gave resident {shopper+1} {amount} cents for food for {child.Id} after hearing about their missed meals.");
        var take=HouseholdNote(shopper,"family_shopping_budget",
            $"I received {amount} cents at home from {giver+1} for groceries after our trips with {child.Id}.");
        var grant=new FamilyShoppingGrant(row.Earlier!,row.Latest!,residents[shopper].Home,quote,amount,
            budget,budget-amount,available,available+amount,give,take,null);
        row.Grants++;
        row.GrantedCents+=amount;
        row.LatestGrant=grant;
        row.FirstGrant??=grant;
    }

    private FamilyShoppingGrant? UnsettledGrant(int i) =>
        GuardianFood?.Guardians.GetValueOrDefault(i+1)?.LatestGrant is {Next:null} grant ? grant : null;

    private void ObserveFamilyShop(int i,FamilyShoppingGrant grant,int shop,CityEvent checkout,long wallet,long paid,
        long purchased,long previousIntake)
    {
        var row=GuardianFood!.Guardians[i+1];
        long fed=Nutrition!.People[grant.Later.Child-1].Eaten-previousIntake;
        var result=new FamilyShopResult(shop,checkout,wallet,paid,purchased,fed);
        var settled=grant with {Next=result};
        row.LatestGrant=settled;
        if (row.FirstGrant!.Shopper.Id==grant.Shopper.Id) row.FirstGrant=settled;
        if (purchased>0 && fed>0) row.FirstChildPurchase??=settled;
    }

    private IEnumerable<CityEvent> ShoppingMoneyMemories(int id)
    {
        if (GuardianFood is not {} p) yield break;
        foreach (int shopper in new[]{id,Town.Social!.PartnerId[id-1]})
        {
            if (p.Guardians.GetValueOrDefault(shopper) is not {} row) continue;
            foreach (var g in new[]{row.FirstGrant,row.LatestGrant,row.FirstChildPurchase})
            {
                if (g==null) continue;
                if (g.Giver.ResidentId==id) yield return g.Giver;
                if (g.Shopper.ResidentId!=id) continue;
                yield return g.Shopper;
                if (g.Next is {} next) yield return next.Checkout;
            }
        }
    }

    private void VerifyFamilyGrants(int id,FoodRecollections row,Func<MissedChildMeal,MissedChildMeal,bool> pair)
    {
        bool Good(FamilyShoppingGrant g)
        {
            if (GuardianFood!.ContributionsFrom is not int on || !pair(g.Earlier,g.Later) ||
                BornResident(g.Later.Child) is not {} child || g.Giver.ResidentId!=(id==child.Parent?child.OtherParent:child.Parent) ||
                (uint)g.Home>=MapSize*MapSize || g.Shopper.ResidentId!=id || g.Giver.Kind!="family_shopping_contribution" ||
                g.Shopper.Kind!="family_shopping_budget" || g.Giver.Tick<on || g.Giver.Tick<g.Later.Checkout.Tick ||
                g.Giver.Tick-g.Earlier.Checkout.Tick>7*DayMinutes || g.Giver.Tick!=g.Shopper.Tick || g.Shopper.Tick>tick ||
                g.Giver.Id<=g.Later.Checkout.Id || g.Shopper.Id!=g.Giver.Id+1 || g.Shopper.Id>eventId ||
                g.Quote!=GroceryPrice(g.Later.Shop) || g.ShopperBefore<0 || g.ShopperBefore>=g.Quote || g.GiverAfter<g.Quote ||
                g.Amount<=0 || g.Amount!=g.GiverBefore-g.GiverAfter || g.Amount!=g.ShopperAfter-g.ShopperBefore ||
                g.ShopperAfter<g.Quote || g.ShopperAfter>2*g.Quote) return false;
            return g.Next==null || g.Next is {} n && (uint)n.Shop<ShopCount && n.Checkout.ResidentId==id &&
                n.Checkout.Tick>=g.Shopper.Tick && n.Checkout.Tick<=tick && n.Checkout.Id>g.Shopper.Id &&
                n.Checkout.Id<=eventId && n.Wallet>=n.Paid && n.Bought is >=0 and <=3 && n.Paid==n.Bought*GroceryPrice(n.Shop) &&
                n.ChildPortions is >=0 and <=1 && (n.Bought>0?n.Checkout.Kind=="purchase":n.Checkout.Kind is "purchase_missed" or "waste_closure");
        }
        if (row.Grants<0 || row.GrantedCents<0 || (row.Grants==0)!=(row.GrantedCents==0) ||
            (row.Grants>0)!=(row.FirstGrant!=null) || (row.Grants>0)!=(row.LatestGrant!=null) ||
            row.FirstGrant is {} first && (!Good(first) || row.GrantedCents<first.Amount ||
                first.Shopper.Id>row.LatestGrant!.Shopper.Id || (row.Grants==1)!=(first==row.LatestGrant)) ||
            row.LatestGrant is {} last && (!Good(last) || row.GrantedCents<last.Amount) ||
            row.FirstChildPurchase is {} fed && (!Good(fed) || fed.Next is not {Bought:>0,ChildPortions:1}))
            throw new InvalidDataException("Invalid household shopping contribution or checkout.");
    }
}
