using System.Diagnostics.CodeAnalysis;

namespace SocietySim.Hosting;

internal sealed partial class Social
{
    /// <summary>
    /// What one person holds that has neither ended nor been withdrawn, by subject and in the order it came. People ask about one
    /// place at a time, many times a tick, and must not read everything they ever heard for it.
    /// </summary>
    private sealed class LiveNews
    {
        private readonly Dictionary<string, List<SocialReport>> subjects = new(StringComparer.Ordinal);
        private long firstEnd = long.MaxValue;
        private long earliest;

        /// <param name="takesBack">What a withdrawal takes back, if this person holds it.</param>
        internal void Receive(SocialReport row, bool withdrawn, SocialReport? takesBack)
        {
            Clean(row.Received);
            if (row.Retracts != null)
            {
                // Never trust the withdrawal's own subject. A liar's letter can share its name with someone else's news.
                if (takesBack != null && subjects.TryGetValue(takesBack.Subject, out var old) &&
                    old.RemoveAll(r => r.Origin == row.Retracts) > 0 && old.Count == 0) subjects.Remove(takesBack.Subject);
                return;
            }
            if (withdrawn) return;
            if (!subjects.TryGetValue(row.Subject, out var rows)) subjects.Add(row.Subject, rows = new(1));
            rows.Add(row);
            firstEnd = Math.Min(firstEnd, row.Until);
        }

        /// <summary>Only for the present. Asked about a tick before the last message or the last cleaning, it refuses.</summary>
        internal bool TryRead(string subject, long at, [NotNullWhen(true)] out IReadOnlyList<SocialReport>? rows)
        {
            rows = null;
            if (at < earliest) return false;
            Clean(at);
            rows = subjects.TryGetValue(subject, out var found) ? found : [];
            return true;
        }

        private void Clean(long at)
        {
            earliest = Math.Max(earliest, at);
            if (at < firstEnd) return;
            firstEnd = long.MaxValue;
            foreach (var (subject, rows) in subjects)
            {
                rows.RemoveAll(r => at >= r.Until);
                if (rows.Count == 0) subjects.Remove(subject);
                else firstEnd = Math.Min(firstEnd, rows.Min(r => r.Until));
            }
        }
    }
}
