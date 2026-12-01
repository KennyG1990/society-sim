namespace Brickward.CombinedLoad;

public sealed record ArithmeticRule(string Input, string Expression, double Scale, double MinScale, double MaxScale, int Samples);
public sealed record ArithmeticForecast(ArithmeticRule Rule, int? PredictedMs);
internal readonly record struct InstrumentPair(int Height, int Time);

// This learner receives pairs of instrument readings. Neither the world nor the flight implementation is a dependency.
internal static class ArithmeticSearch
{
    internal const int Limit = 4000;
    internal sealed record Feature(string Code, string Text, double[] Table);
    internal sealed record Fit(ArithmeticRule Rule, Feature Feature, bool Direct)
    {
        internal int? Predict(int height)
        {
            if (Direct)
            {
                double time = Math.Ceiling(Rule.Scale * Feature.Table[height]);
                return time is >= 1 and <= Limit ? (int)time : null;
            }
            int lo=1, hi=Limit;
            if (Rule.Scale * Feature.Table[hi] < height) return null;
            while (lo<hi)
            {
                int middle=(lo+hi)/2;
                if (Rule.Scale * Feature.Table[middle] >= height) hi=middle;
                else lo=middle+1;
            }
            return lo;
        }
    }

    // Enumerate expression trees in increasing size, in the same postfix notation as the support bench.
    // Keep intermediates with different absolute scales: subsequent addition can make that difference observable.
    private static readonly int[] SignatureInputs = [1,2,3,5,7,11,13,17];
    private static string Signature(double[] table,double divisor) => string.Join("|",
        SignatureInputs.Select(i=>(table[i]/divisor).ToString("G13",System.Globalization.CultureInfo.InvariantCulture)));
    private static readonly Feature[] Features = Build();
    private static Feature[] Build()
    {
        List<Feature> all=[];
        HashSet<string> signatures=[];
        void Add(string code,string text,Func<int,double> value)
        {
            var table=new double[Limit+1];
            for (int x=1;x<=Limit;x++)
            {
                table[x]=value(x);
                if (!double.IsFinite(table[x])) return;
            }
            // Up to five nodes gives rational polynomials of degree at most three.
            string signature=Signature(table,1);
            if (signatures.Add(signature)) all.Add(new(code,text,table));
        }
        Add("x","x",x=>x);
        Add("1","1",x=>1);
        for (int size=3;size<=5;size+=2)
        {
            var smaller=all.ToArray();
            foreach (var a in smaller)
                foreach (var b in smaller.Where(b=>a.Code.Length+b.Code.Length+1==size))
                    foreach (char op in "+-*/")
                    {
                        if ((op=='+' || op=='*') && string.CompareOrdinal(a.Code,b.Code)>0) continue;
                        Add(a.Code+b.Code+op,$"({a.Text} {op} {b.Text})",i=>op switch {
                            '+' => a.Table[i]+b.Table[i], '-' => a.Table[i]-b.Table[i],
                            '*' => a.Table[i]*b.Table[i], _ => a.Table[i]/b.Table[i] });
                    }
        }
        // Test positive increasing curves and the constant baseline, retaining the shortest representative
        // of each proportional shape since a separately fitted scale already covers scalar multiples.
        var shapes=new HashSet<string>();
        return all.Where(f=>f.Table[1]>0 && (f.Code=="1" || Enumerable.Range(2,Limit-1).All(i=>f.Table[i]>f.Table[i-1])))
            .Where(f=>shapes.Add(Signature(f.Table,f.Table[1]))).ToArray();
    }

    internal static List<Fit> FromReadings(IReadOnlyList<InstrumentPair> samples)
    {
        List<Fit> fits=[];
        if (samples.Count==0) return fits;
        foreach (var f in Features)
            foreach (bool direct in new[]{true,false})
            {
                if (!direct && f.Code=="1") continue;
                double lower=0,upper=double.PositiveInfinity;
                foreach (var (h,t) in samples)
                {
                    if (h is <1 or >Limit || t is <1 or >Limit) throw new ArgumentOutOfRangeException(nameof(samples));
                    // A whole-ms stamp t brackets the contact in (t-1,t]. The marked height is exact.
                    if (direct)
                    {
                        lower=Math.Max(lower,(t-1)/f.Table[h]);
                        upper=Math.Min(upper,t/f.Table[h]);
                    }
                    else
                    {
                        lower=Math.Max(lower,h/f.Table[t]);
                        if (t>1) upper=Math.Min(upper,h/f.Table[t-1]);
                    }
                }
                if (!(lower<upper) || !double.IsFinite(upper)) continue;
                var rule=new ArithmeticRule(direct ? "height_mm" : "time_ms",f.Text,(lower+upper)/2,lower,upper,samples.Count);
                fits.Add(new(rule,f,direct));
            }
        return fits.OrderBy(f=>f.Feature.Code.Length).ThenBy(f=>f.Feature.Code,StringComparer.Ordinal)
            .ThenByDescending(f=>f.Direct).ToList();
    }
}
