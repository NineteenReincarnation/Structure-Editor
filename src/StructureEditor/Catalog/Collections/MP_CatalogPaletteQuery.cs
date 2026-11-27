namespace StructureEditor;

// Ordered catalog result selection. Accepts plain data only; no WinForms,
// Program.Paths, persisted settings, or mutations of the source catalog.
internal static class MP_CatalogPaletteQuery
{
    internal static CatalogItem[] Select(IEnumerable<CatalogItem> candidates,
        int scope, ICollection<string> favorites, IList<string> recentAssets)
        => Select(candidates.Select(item => (item, 0)), scope, favorites, recentAssets);

    internal static CatalogItem[] Select(IEnumerable<(CatalogItem Item, int Rank)> candidates,
        int scope, ICollection<string> favorites, IList<string> recentAssets)
    {
        return candidates
            .Where(hit => CatalogCollections.Matches(hit.Item, scope, favorites, recentAssets))
            .OrderBy(hit => hit.Rank)
            .ThenBy(hit => scope == 3
                ? recentAssets.IndexOf(CatalogCollections.Key(hit.Item))
                : CatalogGrouping.Order(hit.Item.Group))
            .ThenBy(hit => hit.Item.Pack == "Core" ? 0 : 1)
            .ThenBy(hit => hit.Item.Label)
            .Select(hit => hit.Item)
            .ToArray();
    }
}
