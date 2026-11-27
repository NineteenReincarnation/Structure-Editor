namespace StructureEditor;

// Cell lookups serve painting, hit testing and linked graphics without scanning the document.
internal sealed class StructureIndex
{
    private const int ChunkShift = 4;
    public const int ChunkSize = 1 << ChunkShift;
    public readonly Dictionary<Point, PlacedItem> Solid = new(), Terrain = new();
    public readonly Dictionary<Point, PlacedItem> Roofs = new();
    public readonly Dictionary<string, PlacedItem> Markers = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<Point, HashSet<PlacedItem>> TerrainChunks = new();
    private readonly Catalog catalog;
    public StructureIndex(Catalog catalog) => this.catalog = catalog;
    public static Point Chunk(Point cell) => new(cell.X >> ChunkShift, cell.Y >> ChunkShift);
    public void Add(PlacedItem item)
    {
        if (item.Kind == "Roof") { Roofs[new(item.X, item.Z)] = item; return; }
        if (item.Kind == "Marker")
        {
            if (!string.IsNullOrWhiteSpace(item.DefName)) Markers[item.DefName] = item;
            return;
        }
        if (item.Kind == "Terrain")
        {
            Point cell = new(item.X, item.Z), chunk = Chunk(cell);
            Terrain[cell] = item;
            if (!TerrainChunks.TryGetValue(chunk, out var items)) TerrainChunks[chunk] = items = new();
            items.Add(item);
        }
        else foreach (Point cell in StructureDocument.Footprint(item, catalog).GetCells()) Solid[cell] = item;
    }
    public void Remove(PlacedItem item)
    {
        if (item.Kind == "Roof")
        {
            Point cell = new(item.X, item.Z);
            if (Roofs.GetValueOrDefault(cell) == item) Roofs.Remove(cell);
            return;
        }
        if (item.Kind == "Marker")
        {
            if (item.DefName != null && Markers.GetValueOrDefault(item.DefName) == item) Markers.Remove(item.DefName);
            return;
        }
        if (item.Kind == "Terrain")
        {
            Point cell = new(item.X, item.Z), chunk = Chunk(cell);
            if (Terrain.GetValueOrDefault(cell) == item) Terrain.Remove(cell);
            if (TerrainChunks.TryGetValue(chunk, out var items)) { items.Remove(item); if (items.Count == 0) TerrainChunks.Remove(chunk); }
        }
        else foreach (Point cell in StructureDocument.Footprint(item, catalog).GetCells())
            if (Solid.GetValueOrDefault(cell) == item) Solid.Remove(cell);
    }
    public PlacedItem Hit(Point cell, string layer)
    {
        if (layer == "Roof") return Roofs.GetValueOrDefault(cell);
        if (layer == "Marker") return Markers.Values.LastOrDefault(item => item.X == cell.X && item.Z == cell.Y);
        if (layer != "Terrain" && Solid.TryGetValue(cell, out var solid) && (layer == null || solid.Kind == layer)) return solid;
        return layer == null || layer == "Terrain" ? Terrain.GetValueOrDefault(cell) : null;
    }
    private static bool SameBuilding(PlacedItem candidate, PlacedItem other) => candidate.Kind == "Building" && other.Kind == "Building" && candidate.DefName == other.DefName;
    public HashSet<PlacedItem> ReplacedBuildings(IEnumerable<PlacedItem> candidates)
    {
        var replaced = new HashSet<PlacedItem>();
        foreach (var item in candidates)
            if (item.Kind == "Building")
                foreach (Point cell in StructureDocument.Footprint(item, catalog).GetCells())
                    if (Solid.TryGetValue(cell, out var old) && SameBuilding(item, old)) replaced.Add(old);
        return replaced;
    }
    public bool CanPlace(IEnumerable<PlacedItem> candidates, HashSet<PlacedItem> ignored = null, bool replaceTerrain = false, bool replaceSameBuildings = false)
    {
        var replaced = replaceSameBuildings ? ReplacedBuildings(candidates) : null;
        HashSet<Point> occupied = new(), floors = new(), roofs = new();
        var markerNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PlacedItem item in candidates)
        {
            if (item.Kind == "Marker")
            {
                if (string.IsNullOrWhiteSpace(item.DefName) || !markerNames.Add(item.DefName)) return false;
                if (Markers.TryGetValue(item.DefName, out var old) && ignored?.Contains(old) != true) return false;
            }
            else if (StructureDocument.IsSurface(item.Kind))
            {
                Point p = new(item.X, item.Z);
                bool roof = item.Kind == "Roof";
                if (!(roof ? roofs : floors).Add(p)) return false;
                if (!replaceTerrain && (roof ? Roofs : Terrain).TryGetValue(p, out var surface) && ignored?.Contains(surface) != true) return false;
            }
            else foreach (Point p in StructureDocument.Footprint(item, catalog).GetCells())
            {
                if (!occupied.Add(p)) return false;
                if (Solid.TryGetValue(p, out var other) && ignored?.Contains(other) != true && replaced?.Contains(other) != true) return false;
            }
        }
        return true;
    }
}
