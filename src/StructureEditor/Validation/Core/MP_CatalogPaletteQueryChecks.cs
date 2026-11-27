namespace StructureEditor;

// Offline contract: catalog order and scopes must stay identical after
// decoupling the palette query from WinForms and Program.Paths.
internal static class MP_CatalogPaletteQueryChecks
{
    internal static void Run()
    {
        var wall = new CatalogItem
        {
            Kind = "Building", DefName = "Wall", Label = "墙",
            Pack = "Core", Group = "防御设施"
        };
        var door = new CatalogItem
        {
            Kind = "Building", DefName = "Autodoor", Label = "自动门",
            Pack = "Royalty", Group = "防御设施"
        };
        var mod = new CatalogItem
        {
            Kind = "Building", DefName = "MP_TestWall", Label = "扩展墙",
            Pack = "MyMod", Group = "防御设施", IsMod = true
        };
        var favorites = new List<string> { CatalogCollections.Key(door) };
        var recent = new List<string>
        {
            CatalogCollections.Key(door), CatalogCollections.Key(wall)
        };
        CatalogItem[] source = [wall, mod, door];

        var favoritesOnly = MP_CatalogPaletteQuery.Select(source, 2, favorites, recent);
        if (favoritesOnly.Length != 1 || !ReferenceEquals(favoritesOnly[0], door))
            throw new InvalidOperationException("Favorite scope no longer matches.");

        var recentOnly = MP_CatalogPaletteQuery.Select(source, 3, favorites, recent);
        if (recentOnly.Length != 2 || !ReferenceEquals(recentOnly[0], door)
            || !ReferenceEquals(recentOnly[1], wall))
            throw new InvalidOperationException("Recent-asset order changed.");

        var modsOnly = MP_CatalogPaletteQuery.Select(source, 5, favorites, recent);
        var vanillaOnly = MP_CatalogPaletteQuery.Select(source, 6, favorites, recent);
        if (modsOnly.Length != 1 || !ReferenceEquals(modsOnly[0], mod)
            || vanillaOnly.Length != 2 || vanillaOnly.Contains(mod))
            throw new InvalidOperationException("Source scope filtering changed.");

        var commonOnly = MP_CatalogPaletteQuery.Select(source, 1, favorites, recent);
        if (commonOnly.Length != 2 || commonOnly.Contains(mod))
            throw new InvalidOperationException("Common-asset scope changed.");

        if (MP_CatalogPaletteQuery.Select(source, 0, favorites, recent).Length != 3)
            throw new InvalidOperationException("Unfiltered catalog lost entries.");
        CheckFuzzySearch();
    }

    private static void CheckFuzzySearch()
    {
        using var catalog = new Catalog();
        catalog.Items.AddRange([
            new() { Kind = "Building", DefName = "MP_MechanoidCladdedWall", Label = "机械覆面墙", Pack = "MechProtocol", IsMod = true, Group = "结构" },
            new() { Kind = "Building", DefName = "Reversed", Label = "墙机械" },
            new() { Kind = "Building", DefName = "SplitFields", Label = "机械", Group = "墙" },
            new() { Kind = "Building", DefName = "ShortGap", Label = "机械甲墙" },
            new() { Kind = "Building", DefName = "Prefix", Label = "机械墙残骸" },
            new() { Kind = "Building", DefName = "Exact", Label = "机械墙" },
            new() { Kind = "Building", DefName = "Continuous", Label = "强化机械墙" },
            new() { Kind = "Building", DefName = "Relay", Label = "轨道中继核心" }
        ]);
        var matching = catalog.QueryRanked(null, null, null, "机械墙");
        var ranked = MP_CatalogPaletteQuery.Select(matching, 0, [], []);
        if (!ranked.Select(item => item.DefName).SequenceEqual(
            new[] { "Exact", "Prefix", "Continuous", "ShortGap", "MP_MechanoidCladdedWall" }))
            throw new InvalidOperationException("Search must rank exact names, continuous hits and ordered fuzzy hits.");
        if (catalog.Query("Building", "MechProtocol", "结构", "机械 墙").Single().DefName != "MP_MechanoidCladdedWall" ||
            catalog.Query(null, null, null, "mp_mechwall").Single().DefName != "MP_MechanoidCladdedWall" ||
            catalog.Query(null, null, null, "轨道核心").Single().DefName != "Relay")
            throw new InvalidOperationException("Ordered fuzzy search must compose with filters, spaces and case-insensitive DefNames.");
        if (MP_CatalogPaletteQuery.Select(matching, 5, [], []).Single().DefName != "MP_MechanoidCladdedWall")
            throw new InvalidOperationException("The collection filter must still apply to fuzzy results.");
    }
}
