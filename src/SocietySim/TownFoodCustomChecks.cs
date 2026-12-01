namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private void VerifyFoodCustoms(SocialLifeState social)
    {
        if (Customs is not {} c) return;
        int n=residents.Length;
        bool Person(int id) => id>0 && id<=n;
        bool Owned(CityEvent e,int owner) => Person(owner) && e.ResidentId==owner && e.Tick>=c.Started &&
            e.Tick<=tick && e.Id>0 && e.Id<=residents[owner-1].LastEventId;
        if (Town.Culture==null || Law==null || c.Started<0 || c.Started>tick || c.Carrying.Length!=n ||
            c.Examples.Length!=n || c.LastAction.Length!=n || c.Requests<0 || c.Given<0 || c.Given>c.Requests ||
            c.Requests>Town.Culture.Visits.Sum() || c.Changed<0 || c.Changed>c.Given || (c.FirstGift!=null)!=(c.Given>0) || (c.FirstChanged!=null)!=(c.Changed>0))
            throw new InvalidDataException("Invalid food custom ledger.");

        bool ValidGift(PlazaMeal m)
        {
            if (!Person(m.Giver) || !Person(m.Requester) || m.Giver==m.Requester || social.PartnerId[m.Giver-1]==m.Requester ||
                (uint)m.Ward>=DistrictCount || m.GiverHunger is <0 or >100 || m.HungerBefore is <30 or >100 ||
                m.HungerAfter!=Math.Max(0,m.HungerBefore-PortionRelief) || m.Baseline is <5 or >90 ||
                !Owned(m.Answer,m.Giver) || !Owned(m.Response,m.Requester) || !m.Given || m.Response.Kind!="plaza_meal_eaten" ||
                m.Response.Tick!=m.Answer.Tick || m.Response.Id<=m.Answer.Id || m.Draw>=m.Threshold ||
                m.Draw!=(int)(SocialDraw(m.Giver,m.Requester,m.Answer.Tick,4373)%100) ||
                m.Answer.Summary!=AnswerWords(m.Requester,true,m.Draw>=m.Baseline ? c.Examples[m.Giver-1] : null) ||
                m.Response.Summary!=RequestWords(m.Giver,true)) return false;
            if (m.ExampleId==0) return m.Threshold==m.Baseline;
            var source=c.Examples[m.Giver-1];
            return source!=null && source.Witness.Id==m.ExampleId && source.Witness.Id<m.Answer.Id &&
                source.Witness.Tick<m.Answer.Tick && m.Threshold==Math.Min(95,m.Baseline+25);
        }

        for (int i=0;i<n;i++)
        {
            if (c.Carrying[i] && (social.Pantry[i]!=1 || Town.Activity[i] is not
                    ("going to the plaza" or "at the plaza" or "returning from the plaza")))
                throw new InvalidDataException("Carried plaza food has no owner in transit.");
            if (c.LastAction[i] is {} action && (!Owned(action,i+1) || action.Kind is not
                    ("plaza_meal_given" or "plaza_meal_kept" or "plaza_meal_eaten" or "plaza_meal_refused")))
                throw new InvalidDataException("Invalid personal plaza meal receipt.");
            if (c.Examples[i] is not {} example) continue;
            var meal=example.Meal;
            var w=example.Witness;
            if (!ValidGift(meal) || i+1==meal.Giver || i+1==meal.Requester || !Owned(w,i+1) ||
                w.Tick!=meal.Answer.Tick || w.Id<=meal.Response.Id || w.Kind!="food_custom_seen" || w.Summary!=WitnessWords(meal))
                throw new InvalidDataException("Invalid witnessed food custom.");
        }
        if (c.FirstGift is {} first && (first.ExampleId!=0 || !ValidGift(first)) || c.FirstChanged is {} changed &&
            (!ValidGift(changed) || changed.ExampleId==0 || changed.Draw<changed.Baseline ||
             c.FirstGift!.Answer.Id>=changed.Answer.Id))
            throw new InvalidDataException("Invalid food custom decision evidence.");
    }
}
