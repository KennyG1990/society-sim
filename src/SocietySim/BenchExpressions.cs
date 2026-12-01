namespace Brickward.CombinedLoad;

// This search sees the two experimental controls and filed readings. It has no access to the bench implementation.
internal static class BenchExpressions
{
    internal sealed record Model(string Code, string Text, int[] Values);
    internal const int Cases = 45;
    internal static int Load(int key) => 1 + key / 9;
    internal static int Flexible(int key) => key % 9;
    private static readonly Dictionary<string, Model> Basic = Build(5);
    private static class DeeperSearch
    {
        internal static readonly Dictionary<string, Model> Models = Build(7);
    }

    internal static Model Lookup(string code) => code.Length <= 5 ? Basic[code] : DeeperSearch.Models[code];

    private static Dictionary<string, Model> Build(int maximumSize)
    {
        var all = new Dictionary<string, Model>();
        var signatures = new HashSet<string>();
        void Add(string code, string text, int[] values)
        {
            if (signatures.Add(string.Join(",", values))) all.Add(code, new(code, text, values));
        }
        foreach (char c in "LF012")
            Add(c.ToString(), c switch { 'L' => "load", 'F' => "flexible pieces", _ => c.ToString() },
                Enumerable.Range(0, Cases).Select(k => c == 'L' ? Load(k) : c == 'F' ? Flexible(k) : c-'0').ToArray());
        for (int size = 3; size <= maximumSize; size += 2)
        {
            var available = all.Values.ToArray();
            foreach (var a in available)
                foreach (var b in available.Where(b => a.Code.Length + b.Code.Length + 1 == size))
                    foreach (char op in "+-*")
                    {
                        if (op != '-' && string.CompareOrdinal(a.Code, b.Code) > 0) continue;
                        Add(a.Code+b.Code+op, $"({a.Text} {op} {b.Text})", a.Values.Zip(b.Values,
                            (x,y) => op == '+' ? x+y : op == '-' ? x-y : x*y).ToArray());
                    }
        }
        return all;
    }

    internal static (Model Lead, Model Rival) Fit(List<BenchDatum> data, int budget)
    {
        var catalogue = budget <= 5 ? Basic : DeeperSearch.Models;
        var ranked = catalogue.Values.Where(m => m.Code.Length <= budget)
            .OrderBy(m => data.Sum(r => Math.Abs(r.Bend - m.Values[r.Setting])))
            .ThenBy(m => m.Code.Length).ThenBy(m => m.Code, StringComparer.Ordinal).Take(2).ToArray();
        return (ranked[0], ranked[1]);
    }

    internal static int[] FreshControls(List<BenchDatum> data, int offset)
    {
        var seen = data.Select(r => r.Setting).ToHashSet();
        var fresh = Enumerable.Range(0, Cases).Select(i => (offset+i)%Cases).Where(k => !seen.Contains(k)).ToArray();
        if (data.Count == 0) return fresh;
        // Hold one control fixed relative to a real earlier measurement.
        return fresh.Where(k => seen.Any(old => Load(old)==Load(k) || Flexible(old)==Flexible(k))).ToArray();
    }
}
