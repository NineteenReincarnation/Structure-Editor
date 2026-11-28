using System.Buffers;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace StructureEditor;

public partial class StructureCanvas
{
    private const int TerrainCacheBudget = 96 * 1024 * 1024;
    private const int TerrainTileBudget = 12 * 1024 * 1024;
    private static readonly int[] TerrainDensities = [4, 8, 16, 32];
    private enum TerrainLayer { Surface, PlatformFace, PlatformRim }
    private readonly record struct TerrainRasterKey(Point Chunk, int Density, TerrainLayer Layer);
    private sealed record TerrainRaster(TerrainRasterKey Key, Bitmap Image, int ByteCount, RectangleF Cells);
    private readonly Dictionary<TerrainRasterKey, LinkedListNode<TerrainRaster>> terrainCache = new();
    private readonly LinkedList<TerrainRaster> terrainAge = new();
    private readonly Dictionary<(string Def, string Stuff, int Rotation, int Mask, int Density), int[]> terrainTiles = new();
    private readonly HashSet<(string Path, int Rotation)> terrainTextureRequests = new();
    private int terrainCacheBytes;
    private int terrainTileBytes;
    public int TerrainCacheBuildCount { get; private set; }

    private void ClearTerrainCache()
    {
        foreach (var raster in terrainAge) raster.Image.Dispose();
        terrainCache.Clear();
        terrainAge.Clear();
        terrainTiles.Clear();
        terrainTextureRequests.Clear();
        terrainCacheBytes = 0;
        terrainTileBytes = 0;
    }

    private void EvictTerrain(LinkedListNode<TerrainRaster> node)
    {
        terrainCache.Remove(node.Value.Key);
        terrainAge.Remove(node);
        terrainCacheBytes -= node.Value.ByteCount;
        node.Value.Image.Dispose();
    }

    private void InvalidateTerrain(Rectangle cells)
    {
        if (terrainCache.Count == 0 && platformEdgeChunks.Count == 0) return;
        cells.Inflate(1, 1);
        Point min = StructureIndex.Chunk(cells.Location);
        Point max = StructureIndex.Chunk(new(cells.Right - 1, cells.Bottom - 1));
        for (int z = min.Y; z <= max.Y; z++)
            for (int x = min.X; x <= max.X; x++)
            {
                Point chunk = new(x, z);
                bool hasEdges = platformEdgeChunks.Remove(chunk);
                foreach (int density in TerrainDensities)
                {
                    EvictTerrain(new TerrainRasterKey(chunk, density, TerrainLayer.Surface));
                    if (!hasEdges) continue;
                    EvictTerrain(new TerrainRasterKey(chunk, density, TerrainLayer.PlatformFace));
                    EvictTerrain(new TerrainRasterKey(chunk, density, TerrainLayer.PlatformRim));
                }
            }
    }

    private void EvictTerrain(TerrainRasterKey key)
    {
        if (terrainCache.TryGetValue(key, out var stale)) EvictTerrain(stale);
    }

    private TerrainRaster FindTerrainRaster(TerrainRasterKey key)
    {
        if (!terrainCache.TryGetValue(key, out var cached)) return null;
        terrainAge.Remove(cached);
        terrainAge.AddLast(cached);
        return cached.Value;
    }

    private TerrainRaster CacheTerrainRaster(TerrainRasterKey key, Bitmap image, RectangleF cells = default)
    {
        int bytes = image.Width * image.Height * sizeof(int);
        while (terrainCacheBytes + bytes > TerrainCacheBudget && terrainAge.First != null)
            EvictTerrain(terrainAge.First);
        terrainCacheBytes += bytes;
        var raster = new TerrainRaster(key, image, bytes, cells);
        terrainCache.Add(key, terrainAge.AddLast(raster));
        return raster;
    }

    private Bitmap TerrainChunk(Point chunk, int density)
    {
        var key = new TerrainRasterKey(chunk, density, TerrainLayer.Surface);
        if (FindTerrainRaster(key) is { } cached) return cached.Image;
        int pixelWidth = StructureIndex.ChunkSize * density;
        int pixelCount = pixelWidth * pixelWidth;
        int[] pixels = ArrayPool<int>.Shared.Rent(pixelCount);
        Bitmap image = new(pixelWidth, pixelWidth, PixelFormat.Format32bppPArgb);
        try
        {
            pixels.AsSpan(0, pixelCount).Clear();
            foreach (var item in index.TerrainChunks[chunk])
            {
                if (Catalog.Find("Terrain", item.DefName)?.DontRenderTerrain == true) continue;
                int x = (item.X - chunk.X * StructureIndex.ChunkSize) * density;
                int y = ((chunk.Y + 1) * StructureIndex.ChunkSize - 1 - item.Z) * density;
                int[] tile = TerrainTile(item, density);
                for (int row = 0; row < density; row++)
                    tile.AsSpan(row * density, density).CopyTo(pixels.AsSpan((y + row) * pixelWidth + x, density));
            }
            CopyTerrainPixels(image, pixels, write: true);
        }
        catch { image.Dispose(); throw; }
        finally { ArrayPool<int>.Shared.Return(pixels); }

        TerrainCacheBuildCount++;
        return CacheTerrainRaster(key, image).Image;
    }

    private static void DrawTerrainRaster(Graphics graphics, Bitmap image, RectangleF bounds, RectangleF viewport)
    {
        RectangleF visible = RectangleF.Intersect(bounds, viewport);
        if (visible.Width <= 0 || visible.Height <= 0) return;
        if (bounds.Width == image.Width && bounds.Height == image.Height &&
            bounds.X == MathF.Truncate(bounds.X) && bounds.Y == MathF.Truncate(bounds.Y))
            graphics.DrawImageUnscaled(image, (int)bounds.X, (int)bounds.Y);
        else if (visible.Width * visible.Height < bounds.Width * bounds.Height * .5f)
        {
            float x = image.Width / bounds.Width, y = image.Height / bounds.Height;
            RectangleF source = new((visible.X - bounds.X) * x, (visible.Y - bounds.Y) * y,
                visible.Width * x, visible.Height * y);
            graphics.DrawImage(image, visible, source, GraphicsUnit.Pixel);
        }
        else graphics.DrawImage(image, bounds);
    }

    private int[] TerrainTile(PlacedItem item, int density)
    {
        var entry = Catalog.Find("Terrain", item.DefName);
        int mask = entry?.Linked == true || LinkedGraphics.IsSeamJoinable(entry)
            ? LinkedGraphics.Mask(item, Catalog, index.Terrain, entry) : 0;
        var key = (item.DefName, item.Stuff, item.Rotation, mask, density);
        if (terrainTiles.TryGetValue(key, out var pixels)) return pixels;

        using var image = new Bitmap(density, density, PixelFormat.Format32bppPArgb);
        using (Graphics graphics = Graphics.FromImage(image))
        {
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            string path = entry == null ? null : Catalog.TextureFor(entry, item.Stuff);
            Color tint = entry == null ? Color.White : item.Stuff == null ? entry.Color : Catalog.MaterialColor(item.Stuff, entry.Color);
            if (SceneTexture(path, item.Rotation, terrainTextureRequests)?.Draw(bitmap =>
                DrawTinted(graphics, bitmap, new(0, 0, density, density),
                    LinkedGraphics.GraphicSource(entry, bitmap, path, mask), tint, 1)) != true)
            {
                RectangleF tileBounds = new(0, 0, density, density);
                if (entry == null) DrawMissingTexture(graphics, tileBounds, density);
                else DrawTexturePlaceholder(graphics, tileBounds, tint, 1);
            }
        }
        pixels = new int[density * density];
        CopyTerrainPixels(image, pixels, write: false);
        int bytes = pixels.Length * sizeof(int);
        if (terrainTileBytes + bytes > TerrainTileBudget)
        {
            terrainTiles.Clear();
            terrainTileBytes = 0;
        }
        terrainTiles.Add(key, pixels);
        terrainTileBytes += bytes;
        return pixels;
    }

    private static void CopyTerrainPixels(Bitmap bitmap, int[] pixels, bool write)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        var data = bitmap.LockBits(new(0, 0, width, height),
            write ? ImageLockMode.WriteOnly : ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (data.Stride == width * sizeof(int))
            {
                if (write) Marshal.Copy(pixels, 0, data.Scan0, width * height);
                else Marshal.Copy(data.Scan0, pixels, 0, width * height);
            }
            else
                for (int row = 0; row < height; row++)
                {
                    IntPtr line = IntPtr.Add(data.Scan0, row * data.Stride);
                    if (write) Marshal.Copy(pixels, row * width, line, width);
                    else Marshal.Copy(line, pixels, row * width, width);
                }
        }
        finally { bitmap.UnlockBits(data); }
    }
}
