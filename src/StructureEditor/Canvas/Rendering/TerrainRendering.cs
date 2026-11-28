using System.Buffers;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace StructureEditor;

public partial class StructureCanvas
{
    private const int TerrainCacheBudget = 96 * 1024 * 1024;
    private const int TerrainTileBudget = 12 * 1024 * 1024;
    private static readonly int[] TerrainDensities = [4, 8, 16, 32];
    private sealed record TerrainRaster((Point Chunk, int Density) Key, Bitmap Image, int ByteCount);
    private readonly Dictionary<(Point Chunk, int Density), LinkedListNode<TerrainRaster>> terrainCache = new();
    private readonly LinkedList<TerrainRaster> terrainAge = new();
    private readonly Dictionary<(string Def, string Stuff, int Rotation, int Mask, int Density), int[]> terrainTiles = new();
    private int terrainCacheBytes;
    private int terrainTileBytes;
    public int TerrainCacheBuildCount { get; private set; }

    private void ClearTerrainCache()
    {
        foreach (var raster in terrainAge) raster.Image.Dispose();
        terrainCache.Clear();
        terrainAge.Clear();
        terrainTiles.Clear();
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
                platformEdgeChunks.Remove(new(x, z));
                foreach (int density in TerrainDensities)
                    if (terrainCache.TryGetValue((new(x, z), density), out var stale)) EvictTerrain(stale);
            }
    }

    private Bitmap TerrainChunk(Point chunk, int density)
    {
        var key = (chunk, density);
        if (terrainCache.TryGetValue(key, out var cached))
        {
            terrainAge.Remove(cached);
            terrainAge.AddLast(cached);
            return cached.Value.Image;
        }

        int pixelWidth = StructureIndex.ChunkSize * density;
        int pixelCount = pixelWidth * pixelWidth;
        int bytes = pixelCount * sizeof(int);
        while (terrainCacheBytes + bytes > TerrainCacheBudget && terrainAge.First != null)
            EvictTerrain(terrainAge.First);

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
        terrainCacheBytes += bytes;
        terrainCache.Add(key, terrainAge.AddLast(new TerrainRaster(key, image, bytes)));
        return image;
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
            if (SceneTexture(path, item.Rotation)?.Draw(bitmap =>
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
