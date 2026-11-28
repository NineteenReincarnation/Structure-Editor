using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace StructureEditor;

public partial class StructureCanvas
{
    private const int NorthEdge = 1, EastEdge = 2, SouthEdge = 4, WestEdge = 8;
    private static readonly Point[] EdgeDirections = [new(0, 1), new(1, 0), new(0, -1), new(-1, 0)];
    private readonly record struct EdgeSprite(string Texture, Point Cell, int Turns = 0);
    private sealed record PlatformEdgeChunk(List<EdgeSprite> Rims, List<EdgeSprite> Faces);
    private readonly Dictionary<Point, PlatformEdgeChunk> platformEdgeChunks = new();
    private bool showPlatformEdges = true;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowPlatformEdges
    {
        get => showPlatformEdges;
        set { if (showPlatformEdges != value) { showPlatformEdges = value; Invalidate(); } }
    }

    private bool IsOpenTerrain(int x, int z) =>
        !index.Terrain.TryGetValue(new(x, z), out var item) ||
        Catalog.Find("Terrain", item.DefName)?.DontRenderTerrain == true;

    private PlatformEdgeChunk PlatformEdgesFor(Point chunk, HashSet<PlacedItem> terrain)
    {
        if (platformEdgeChunks.TryGetValue(chunk, out var cached)) return cached;

        PlatformEdgeChunk result = new([], []);
        foreach (var item in terrain)
        {
            var textures = Catalog.Find("Terrain", item.DefName)?.PlatformEdges;
            if (textures == null) continue;
            Point cell = new(item.X, item.Z);
            int open = 0;
            for (int i = 0; i < EdgeDirections.Length; i++)
            {
                Point offset = EdgeDirections[i];
                if (IsOpenTerrain(cell.X + offset.X, cell.Y + offset.Y)) open |= 1 << i;
            }

            AddPlatformRim(result.Rims, textures, cell, open);
            if ((open & SouthEdge) == 0) continue;
            // The face hangs into the space immediately south of the deck.
            string face = (open & (WestEdge | EastEdge)) switch
            {
                WestEdge => textures.Left,
                EastEdge => textures.Right,
                WestEdge | EastEdge => textures.Single,
                _ => textures.Loop is { Length: > 0 } frames
                    ? frames[unchecked((uint)(cell.X * 397) ^ (uint)cell.Y) % (uint)frames.Length]
                    : null
            };
            if (!string.IsNullOrEmpty(face)) result.Faces.Add(new(face, new(cell.X, cell.Y - 2)));
        }
        result.Faces.Sort((a, b) => b.Cell.Y.CompareTo(a.Cell.Y));
        platformEdgeChunks.Add(chunk, result);
        return result;
    }

    private void AddPlatformRim(List<EdgeSprite> rims, PlatformEdgeTextures textures, Point cell, int open)
    {
        void Add(string texture, int turns)
        {
            if (!string.IsNullOrEmpty(texture)) rims.Add(new(texture, cell, turns));
        }

        // The flat strip starts on the south edge, and the outer corner starts on the south-east.
        switch (open)
        {
            case NorthEdge: Add(textures.Flat, 2); break;
            case EastEdge: Add(textures.Flat, 3); break;
            case SouthEdge: Add(textures.Flat, 0); break;
            case WestEdge: Add(textures.Flat, 1); break;
            case NorthEdge | SouthEdge: Add(textures.Flat, 2); Add(textures.Flat, 0); break;
            case EastEdge | WestEdge: Add(textures.Flat, 3); Add(textures.Flat, 1); break;
            case NorthEdge | EastEdge: Add(textures.OuterCorner, 3); break;
            case EastEdge | SouthEdge: Add(textures.OuterCorner, 0); break;
            case SouthEdge | WestEdge: Add(textures.OuterCorner, 1); break;
            case WestEdge | NorthEdge: Add(textures.OuterCorner, 2); break;
            case NorthEdge | EastEdge | SouthEdge: Add(textures.UShape, 3); break;
            case EastEdge | SouthEdge | WestEdge: Add(textures.UShape, 0); break;
            case SouthEdge | WestEdge | NorthEdge: Add(textures.UShape, 1); break;
            case WestEdge | NorthEdge | EastEdge: Add(textures.UShape, 2); break;
            case NorthEdge | EastEdge | SouthEdge | WestEdge: Add(textures.OShape, 0); break;
        }

        for (int i = 0; i < EdgeDirections.Length; i++)
        {
            int next = (i + 1) % EdgeDirections.Length;
            if ((open & ((1 << i) | (1 << next))) != 0) continue;
            Point a = EdgeDirections[i], b = EdgeDirections[next];
            if (IsOpenTerrain(cell.X + a.X + b.X, cell.Y + a.Y + b.Y))
                Add(textures.InnerCorner, (i + 2) % EdgeDirections.Length);
        }
    }

    private TerrainRaster BuildPlatformRaster(TerrainRasterKey key, List<EdgeSprite> sprites)
    {
        List<(CachedTexture Texture, RectangleF Bounds, int Turns)> draws = new(sprites.Count);
        RectangleF bounds = RectangleF.Empty;
        foreach (var sprite in sprites)
        {
            var texture = SceneTexture(sprite.Texture, 0, terrainTextureRequests);
            if (texture == null) continue;
            RectangleF cells = EdgeSpriteBounds(sprite.Cell, texture.Size);
            draws.Add((texture, cells, sprite.Turns));
            bounds = bounds.IsEmpty ? cells : RectangleF.Union(bounds, cells);
        }
        if (draws.Count == 0) return null;

        float density = Math.Min(key.Density, 2046f / Math.Max(bounds.Width, bounds.Height));
        int left = (int)MathF.Floor(bounds.Left * density), top = (int)MathF.Floor(bounds.Top * density);
        int widthPixels = (int)MathF.Ceiling(bounds.Right * density) - left;
        int heightPixels = (int)MathF.Ceiling(bounds.Bottom * density) - top;
        Bitmap image = new(widthPixels, heightPixels, PixelFormat.Format32bppPArgb);
        try
        {
            using Graphics graphics = Graphics.FromImage(image);
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            foreach (var draw in draws)
            {
                var dest = new RectangleF(draw.Bounds.X * density - left, draw.Bounds.Y * density - top,
                    draw.Bounds.Width * density, draw.Bounds.Height * density);
                draw.Texture.Draw(bitmap => DrawEdgeSprite(graphics, bitmap, dest, draw.Turns));
            }
        }
        catch { image.Dispose(); throw; }
        return CacheTerrainRaster(key, image, new(left / density, top / density,
            widthPixels / density, heightPixels / density));
    }

    private static RectangleF EdgeSpriteBounds(Point cell, Size size)
    {
        float width = Math.Max(1f, (float)size.Width / size.Height);
        float height = Math.Max(1f, (float)size.Height / size.Width);
        return new RectangleF(cell.X, 1 - cell.Y - height, width, height);
    }

    private RectangleF EdgeScreenBounds(RectangleF cells) =>
        new(Screen(cells.X - .5f, .5f - cells.Y), new(cells.Width * cellSize, cells.Height * cellSize));

    private static void DrawEdgeSprite(Graphics graphics, Bitmap bitmap, RectangleF bounds, int turns)
    {
        if (turns == 0) { graphics.DrawImage(bitmap, bounds); return; }
        PointF topLeft = bounds.Location, topRight = new(bounds.Right, bounds.Top);
        PointF bottomLeft = new(bounds.Left, bounds.Bottom), bottomRight = new(bounds.Right, bounds.Bottom);
        graphics.DrawImage(bitmap, turns switch
        {
            1 => [topRight, bottomRight, topLeft],
            2 => [bottomRight, bottomLeft, topRight],
            _ => [bottomLeft, topLeft, bottomRight]
        });
    }

    private void DrawPlatformEdges(Graphics graphics, RectangleF viewport, Point min, Point max, int density, bool faces)
    {
        // Draw northern faces first where tall sprites overlap.
        for (int z = max.Y; z >= min.Y; z--)
            for (int x = min.X; x <= max.X; x++)
            {
                Point chunk = new(x, z);
                if (!index.TerrainChunks.TryGetValue(chunk, out var terrain)) continue;
                var edges = PlatformEdgesFor(chunk, terrain);
                var sprites = faces ? edges.Faces : edges.Rims;
                if (sprites.Count == 0) continue;
                if (cellSize > 32)
                {
                    foreach (var sprite in sprites)
                    {
                        var texture = SceneTexture(sprite.Texture, 0);
                        if (texture == null) continue;
                        RectangleF bounds = EdgeScreenBounds(EdgeSpriteBounds(sprite.Cell, texture.Size));
                        if (bounds.IntersectsWith(viewport))
                            texture.Draw(bitmap => DrawEdgeSprite(graphics, bitmap, bounds, sprite.Turns));
                    }
                    continue;
                }
                var key = new TerrainRasterKey(chunk, density, faces ? TerrainLayer.PlatformFace : TerrainLayer.PlatformRim);
                var raster = FindTerrainRaster(key) ?? BuildPlatformRaster(key, sprites);
                if (raster == null) continue;
                DrawTerrainRaster(graphics, raster.Image, EdgeScreenBounds(raster.Cells), viewport);
            }
    }
}
