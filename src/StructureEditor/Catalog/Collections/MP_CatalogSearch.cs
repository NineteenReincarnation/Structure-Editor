namespace StructureEditor;

internal static class MP_CatalogSearch
{
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

    internal static int Score(CatalogItem item, string indexedText, string query, string compact)
    {
        int direct = Math.Min(Direct(item.Label, query), Math.Min(Direct(item.DefName, query), Direct(item.ClusterWikiName, query)));
        if (direct < int.MaxValue) return direct;
        if (indexedText.Contains(query, IgnoreCase)) return 3;

        // Match an ordered subsequence inside one name. Metadata still supports
        // literal search, so unrelated fields cannot supply scattered letters.
        int skipped = Math.Min(Skipped(item.Label, compact),
            Math.Min(Skipped(item.DefName, compact), Skipped(item.ClusterWikiName, compact)));
        return skipped == int.MaxValue ? -1 : 4 + skipped;
    }

    private static int Direct(string name, string query)
    {
        if (name == null) return int.MaxValue;
        if (name.Equals(query, IgnoreCase)) return 0;
        int start = name.IndexOf(query, IgnoreCase);
        return start < 0 ? int.MaxValue : start == 0 ? 1 : 2;
    }

    private static int Skipped(string name, string query)
    {
        if (name == null || query.Length < 2 || name.Length < query.Length) return int.MaxValue;
        int shortest = int.MaxValue;
        int start = 0;
        while (start <= name.Length - query.Length)
        {
            int cursor = start;
            int matched = 0;
            while (cursor < name.Length && matched < query.Length)
                if (Same(name[cursor++], query[matched])) matched++;
            if (matched != query.Length) break;

            int end = cursor;
            // Walk back from the last hit to skip any unnecessary leading gap.
            while (matched > 0)
                if (Same(name[--cursor], query[matched - 1])) matched--;
            shortest = Math.Min(shortest, end - cursor - query.Length);
            if (shortest == 0) break;
            start = cursor + 1;
        }
        return shortest;
    }

    private static bool Same(char a, char b) => a == b || char.ToUpperInvariant(a) == char.ToUpperInvariant(b);
}
