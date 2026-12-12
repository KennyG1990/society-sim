namespace SocietySim.Hosting;

// A candidate must explain the training prefix and survive a test designed to distinguish rivals.
// The selection sample does not count as either the prediction test or its replication.
internal sealed class ComparisonStudy
{
    private sealed record Model(string Name,int[] Terms,int Period=0)
    {
        internal Int128 Evaluate(int n)
        {
            if (Period!=0) return Terms[((n%Period)+Period)%Period];
            Int128 value=Terms[0], choose=1;
            for (int i=1;i<Terms.Length;i++)
            {
                choose=choose*(n-i+1)/i;
                value+=choose*Terms[i];
            }
            return value;
        }
    }

    private readonly List<int> training=[];
    private readonly List<Model> rivals=[];
    private string? author,peer;
    private int count,failures,origin,direction,passed,firstUnused;

    private void Fit()
    {
        int[] differences=training.ToArray();
        var terms=new List<int>();
        for (int k=4;k>0;k--)
        {
            terms.Add(differences[0]);
            for (int j=1;j<k;j++) differences[j-1]=differences[j]-differences[j-1];
        }
        while (terms.Count>1 && terms[^1]==0) terms.RemoveAt(terms.Count-1);
        rivals.Add(new("difference-"+(terms.Count-1),terms.ToArray()));
        if (terms.Count==1) return;
        for (int period=2;period<=4;period++)
        {
            if (training.Where((v,i)=>v!=training[i%period]).Any()) continue;
            var cycle=training.Take(period).ToArray();
            if (rivals.Any(m=>m.Period>0 && period%m.Period==0)) continue;
            rivals.Add(new("period-"+period,cycle,period));
        }
    }

    private int NextOffset()
    {
        if (rivals.Count<2) return firstUnused;
        return Enumerable.Range(firstUnused,16)
            .OrderByDescending(i=>rivals.Select(r=>r.Evaluate(i)).Distinct().Count()).First();
    }

    private void Begin(Reading r)
    {
        origin=r.Input;
        // Keep moving past the last probe across contradictions, including at the direction boundary.
        if (count==0) direction=origin>500000 ? -1 : 1;
        author=r.ActorId;
        peer=null;
        passed=0;
        firstUnused=1;
        training.Clear();
        training.Add(r.Output);
        rivals.Clear();
    }

    internal void Add(Reading r)
    {
        if (count>=4096) throw new InvalidOperationException("Study full.");
        if (count==0) { Begin(r); count++; return; }
        int offset=(r.Input-origin)*direction;
        if (offset!=NextOffset() || passed==0 && r.ActorId!=author || passed==1 && r.ActorId==author)
            throw new ArgumentException("Use the requested new input and the required observer.");
        count++;
        firstUnused=offset+1;
        if (training.Count<4)
        {
            training.Add(r.Output);
            if (training.Count==4) Fit();
            return;
        }
        bool heldOut=rivals.Count==1;
        rivals.RemoveAll(model=>model.Evaluate(offset)!=r.Output);
        if (rivals.Count==0)
        {
            failures++;
            Begin(r);
        }
        else if (heldOut && passed<2)
        {
            passed++;
            if (passed==2) peer=r.ActorId;
        }
    }

    internal Finding View(int? input)
    {
        int next=origin+direction*NextOffset();
        var winner=rivals.Count==1 ? rivals[0] : null;
        Int128? y=winner?.Evaluate(((input??next)-origin)*direction);
        long? forecast=y.HasValue && y.Value>=long.MinValue && y.Value<=long.MaxValue ? (long)y.Value : null;
        string status=rivals.Count==0?"sampling":winner==null?"comparing":
            passed==0?"predicting":passed==1?"awaitingReplication":"replicated";
        return new(status,count,failures,next,author,peer,forecast)
        {
            Candidates=rivals.Select(m=>m.Name).ToArray(), Parameters=winner?.Terms.ToArray(),
            Origin=origin,Direction=direction
        };
    }
}
