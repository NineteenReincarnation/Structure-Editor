namespace StructureEditor;

internal static class LinkedGraphics
{
    private static readonly (int X, int Z)[] Corners = [(-1, -1), (-1, 1), (1, 1), (1, -1)];

    private sealed class MP_AtlasState
    {
        internal bool IsAtlas { get; }
        internal MP_AtlasState(bool isAtlas) => IsAtlas = isAtlas;
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap, MP_AtlasState>
        MP_atlasCache = new();

    // Linked defs can use either a true 4x4 game atlas or an ordinary sprite.
    // Sampling a tile from the latter cuts curtains and similar buildings apart.
    internal static bool IsAtlas(Bitmap image, string texturePath)
    {
        if (image == null || image.Width < 64 || image.Height < 64) return false;
        return MP_atlasCache.GetValue(image, bmp =>
            new MP_AtlasState(DetectAtlas(bmp, texturePath))).IsAtlas;
    }

    private static bool DetectAtlas(Bitmap image, string texturePath)
    {
        string basename = Path.GetFileName((texturePath ?? "").Replace('\\', '/'));
        if (basename.Contains("Atlas", StringComparison.OrdinalIgnoreCase))
            return true;
        if (image.Width % 16 != 0 || image.Height % 16 != 0)
            return false;

        // Native 16-state atlases separate their tiles with alpha gutters.
        int transparent = 0, tested = 0, occupied = 0;
        foreach (int row in new[] { 1, 3, 5, 7 })
        {
            int y = image.Height * row / 8;
            foreach (int seam in new[] { 1, 2, 3 })
            {
                if (image.GetPixel(image.Width * seam / 4, y).A <= 16) transparent++;
                tested++;
            }
        }
        foreach (int col in new[] { 1, 3, 5, 7 })
        {
            int x = image.Width * col / 8;
            foreach (int seam in new[] { 1, 2, 3 })
            {
                if (image.GetPixel(x, image.Height * seam / 4).A <= 16) transparent++;
                tested++;
            }
        }
        foreach (int x in new[] { 1, 3, 5, 7 })
            foreach (int y in new[] { 1, 3, 5, 7 })
                if (image.GetPixel(image.Width * x / 8, image.Height * y / 8).A > 32)
                    occupied++;
        return transparent >= tested * 3 / 4 && occupied >= 5;
    }

    // Curtains/animal flaps use a whole-frame texture in some game versions:
    // treating that as a sixteen-state atlas either shrinks the whole picture
    // to one fragment or repeats its framed edges on every adjacent cell.
    // Do not make every door link: the AnimalFlap is the only native door with
    // this fabric-seam treatment. Other linked defs can also fall back to it
    // when their art isn't an actual atlas.
    internal static bool IsSeamJoinable(CatalogItem entry) =>
        entry != null && (entry.DefName == "AnimalFlap"
            || (entry.Linked && entry.LinkType == "Basic"));

    internal static Rectangle GraphicSource(CatalogItem entry, Bitmap texture, string texturePath, int mask)
    {
        Rectangle full = new(0, 0, texture.Width, texture.Height);
        if (entry == null) return full;
        // Graphic_Multi has directional full images; the curtain does not
        // become a link atlas merely because the bitmap dimensions divide by 16.
        bool explicitAtlas = (texturePath ?? "").Contains("Atlas", StringComparison.OrdinalIgnoreCase);
        if (entry.Linked && (explicitAtlas || (entry.DefName != "AnimalFlap" && IsAtlas(texture, texturePath))))
            return Source(texture.Width, texture.Height, mask);
        if (!IsSeamJoinable(entry) || mask == 0) return full;
        return SeamJoinedSource(texture.Width, texture.Height, mask);
    }

    // Only remove the thin *inner* frame when another compatible piece is
    // directly adjacent. Keep the outer edges of unconnected flaps untouched.
    internal static Rectangle SeamJoinedSource(int width, int height, int mask)
    {
        int edgeX = Math.Max(1, (int)Math.Round(width * 0.065));
        int edgeY = Math.Max(1, (int)Math.Round(height * 0.065));
        edgeX = Math.Min(edgeX, Math.Max(1, width / 6));
        edgeY = Math.Min(edgeY, Math.Max(1, height / 6));
        int left = (mask & 8) != 0 ? edgeX : 0;
        int right = (mask & 2) != 0 ? edgeX : 0;
        int top = (mask & 1) != 0 ? edgeY : 0;
        int bottom = (mask & 4) != 0 ? edgeY : 0;
        return new Rectangle(left, top, Math.Max(1, width - left - right),
            Math.Max(1, height - top - bottom));
    }

    // MaterialAtlasPool samples the inner 3/16 of a 1/4 atlas tile: 1/32 padding on each side.
    internal static Rectangle Source(int width, int height, int mask) => new(
        mask % 4 * width / 4 + width / 32, (3 - mask / 4) * height / 4 + height / 32,
        width * 3 / 16, height * 3 / 16);

    internal static int Mask(PlacedItem item, Catalog catalog, IReadOnlyDictionary<Point, PlacedItem> cells)
    {
        return Mask(item, catalog, cells, catalog.Find(item.Kind, item.DefName));
    }

    internal static int Mask(PlacedItem item, Catalog catalog, IReadOnlyDictionary<Point, PlacedItem> cells, CatalogItem parent) =>
        (Links(item, parent, catalog, cells, 0, 1) ? 1 : 0) |
        (Links(item, parent, catalog, cells, 1, 0) ? 2 : 0) |
        (Links(item, parent, catalog, cells, 0, -1) ? 4 : 0) |
        (Links(item, parent, catalog, cells, -1, 0) ? 8 : 0);

    private static bool Links(PlacedItem item, CatalogItem parent, Catalog catalog, IReadOnlyDictionary<Point, PlacedItem> cells, int dx, int dz)
    {
        if (!cells.TryGetValue(new(item.X + dx, item.Z + dz), out var neighbor)) return false;
        if (neighbor.DefName == item.DefName) return true;
        if (parent?.LinkFlags.Count is not > 0) return false;
        CatalogItem other = catalog.Find(neighbor.Kind, neighbor.DefName);
        // A group flag can also link neighboring different defs; identical
        // curtain pieces link even if their source defs define no linkFlags.
        if (other?.LinkFlags.Count is not > 0) return false;
        foreach (string flag in parent.LinkFlags)
            if (flag != "MapEdge" && other.LinkFlags.Contains(flag)) return true;
        return false;
    }
    internal static int CornerMask(PlacedItem item, Catalog catalog, IReadOnlyDictionary<Point, PlacedItem> cells)
    {
        CatalogItem parent = catalog.Find(item.Kind, item.DefName);
        int mask = 0, bit = 1;
        foreach (var (dx, dz) in Corners)
        {
            if (Links(item, parent, catalog, cells, dx, dz) && Links(item, parent, catalog, cells, dx, 0) && Links(item, parent, catalog, cells, 0, dz)) mask |= bit;
            bit <<= 1;
        }
        return mask;
    }
}
