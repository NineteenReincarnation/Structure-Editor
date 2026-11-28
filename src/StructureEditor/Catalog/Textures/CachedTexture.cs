namespace StructureEditor;

// GDI+ can reject simultaneous reads of one Bitmap, including dimension
// queries during DrawImage. All aliases share the same access and lifetime.
internal sealed class CachedTexture(Bitmap bitmap) : IDisposable
{
    private readonly object gate = new();
    private Bitmap image = bitmap;
    internal Size Size { get; } = bitmap.Size;

    internal bool Draw(Action<Bitmap> draw)
    {
        lock (gate)
        {
            if (image == null) return false;
            draw(image);
            return true;
        }
    }

    internal TResult Read<TResult>(Func<Bitmap, TResult> read)
    {
        lock (gate)
            return image == null ? default : read(image);
    }

    public void Dispose()
    {
        lock (gate)
        {
            image?.Dispose();
            image = null;
        }
    }
}
