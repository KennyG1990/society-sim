namespace SocietySim.Hosting;

internal sealed partial class Social
{
    /// <summary>
    /// What one person can still pass on, oldest first. Expired and withdrawn news leaves the list, so that it can't crowd out
    /// what is new. The answer depends only on what the person received and on the tick, not on when the list was last cleaned.
    /// </summary>
    private sealed class TellableNews
    {
        private const int Window = 16;
        private readonly List<SocialReport> rows = [];
        private long firstEnd = long.MaxValue;

        internal void Add(SocialReport row)
        {
            rows.Add(row);
            firstEnd = Math.Min(firstEnd, row.Until);
        }

        internal void Withdraw(string origin) => rows.RemoveAll(r => r.Origin == origin);

        /// <summary>The newest 16, then 16 of the older ones. Both start at another one each turn.</summary>
        internal IEnumerable<SocialReport> Candidates(long turn, long tick)
        {
            if (tick >= firstEnd)
            {
                rows.RemoveAll(r => tick >= r.Until);
                firstEnd = rows.Count == 0 ? long.MaxValue : rows.Min(r => r.Until);
            }
            int older = Math.Max(0, rows.Count - Window);
            return Turning(older, rows.Count - older, turn).Concat(Turning(0, older, turn));
        }

        private IEnumerable<SocialReport> Turning(int from, int count, long turn)
        {
            for (int i = 0; i < Math.Min(count, Window); i++)
                yield return rows[from + (int)(((turn - 1) % count + i) % count)];
        }
    }
}
