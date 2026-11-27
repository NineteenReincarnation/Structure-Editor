using System.Drawing.Imaging;

namespace StructureEditor;

// Uses only temporary local PNGs/structure placeholders. No RimWorld needed.
internal static class MP_AssetLoadChecks
{
    internal static void Run(string root)
    {
        string texturesFolder = Path.Combine(root, "LookupTextures");
        string deco = Path.Combine(texturesFolder, "Props", "Decor");
        string nested = Path.Combine(deco, "Nested");
        Directory.CreateDirectory(nested);
        using (Bitmap png = new(2, 2))
        {
            png.Save(Path.Combine(deco, "Panel_Smooth.png"), ImageFormat.Png);
            png.Save(Path.Combine(nested, "Panel_Rough.png"), ImageFormat.Png);
            png.Save(Path.Combine(deco, "Panel_Rough.png"), ImageFormat.Png);
        }
        using (TextureLibrary textures = new())
        {
            textures.AddFolder(texturesFolder);
            if (textures.SourceCount != 3)
                throw new InvalidOperationException("Texture source manifest lost entries.");
            if (textures.AppearancePath("Props/Decor", "Rough") != "Props/Decor/Panel_Rough"
                || textures.AppearancePath("Props/Decor", "Unknown") != "Props/Decor/Panel_Smooth")
                throw new InvalidOperationException("Appearance selection included nested or wrong files.");
            if (textures.Get("Props/Decor") == null
                || textures.Get("Props/Decor/Panel_Rough") == null
                || textures.Get("Props") == null)
                throw new InvalidOperationException("Folder prefix texture fallback changed.");
            if (textures.AppearancePath("Props/DoesNotExist", "Smooth") != "Props/DoesNotExist")
                throw new InvalidOperationException("Missing appearance fallback changed.");
            CheckSharedTextureAccess(textures);
        }

        string document = Path.Combine(root, "Room.structure.json");
        File.WriteAllText(document, "{}");
        string preview = Path.Combine(root, "Room.png");
        byte[] sample = [1, 2, 3, 4];
        File.WriteAllBytes(preview, sample);
        string previewCache = Path.Combine(root, "PreviewCache");
        Directory.CreateDirectory(previewCache);
        string id = "MP_TestRoom";
        byte[] read = MP_LibraryPreviewCache.TryRead(document, id, CancellationToken.None, previewCache);
        if (!sample.SequenceEqual(read))
            throw new InvalidOperationException("Existing user preview did not hit fast-path.");

        File.Delete(preview);
        string cached = MP_LibraryPreviewCache.CachePath(document, id, previewCache);
        File.WriteAllBytes(cached, sample);
        DateTime past = DateTime.UtcNow.AddMinutes(-10);
        File.SetLastWriteTimeUtc(document, past);
        File.SetLastWriteTimeUtc(cached, past.AddMinutes(1));
        read = MP_LibraryPreviewCache.TryRead(document, id, CancellationToken.None, previewCache);
        if (!sample.SequenceEqual(read))
            throw new InvalidOperationException("Valid generated preview was not reused.");
        File.SetLastWriteTimeUtc(document, past.AddMinutes(2));
        if (MP_LibraryPreviewCache.TryRead(document, id, CancellationToken.None, previewCache) != null)
            throw new InvalidOperationException("Stale previews must be regenerated.");
    }

    private static void CheckSharedTextureAccess(TextureLibrary textures)
    {
        const string path = "Props/Decor/Panel_Smooth";
        const string aliasPath = "props/decor/panel_smooth";
        var image = textures.Get(path);
        textures.Get(aliasPath, rotation: 0);
        var alias = textures.Request(aliasPath, rotation: 0);
        if (!ReferenceEquals(image, alias))
            throw new InvalidOperationException("Different requests for one texture must share access to the decoded bitmap.");

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var readStarted = new ManualResetEventSlim();
        Task preview = Task.Factory.StartNew(() => image.Draw(bitmap =>
        {
            Rectangle area = new(0, 0, bitmap.Width, bitmap.Height);
            BitmapData data = bitmap.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(5)))
                    throw new InvalidOperationException("Timed out holding the preview bitmap.");
            }
            finally { bitmap.UnlockBits(data); }
        }), TaskCreationOptions.LongRunning);
        Task<Size> paint = null;
        try
        {
            if (!entered.Wait(TimeSpan.FromSeconds(5))) throw new InvalidOperationException("Preview bitmap never became active.");
            paint = Task.Factory.StartNew(() =>
            {
                readStarted.Set();
                return alias.Read(bitmap => bitmap.Size);
            }, TaskCreationOptions.LongRunning);
            if (!readStarted.Wait(TimeSpan.FromSeconds(5)) || paint.Wait(60))
                throw new InvalidOperationException("A canvas read accessed a bitmap that was still in use by the preview.");
            var other = textures.Get("Props/Decor/Panel_Rough");
            if (other.Read(bitmap => bitmap.Width) != 2)
                throw new InvalidOperationException("Using one bitmap must leave different textures available.");
        }
        finally { release.Set(); }
        if (!preview.Wait(TimeSpan.FromSeconds(5)) || !paint.Wait(TimeSpan.FromSeconds(5)) || paint.Result != new Size(2, 2))
            throw new InvalidOperationException("The canvas read failed to resume when the preview released the bitmap.");

        textures.Dispose();
        if (alias.Draw(_ => throw new InvalidOperationException("A retired bitmap was drawn."))
            || alias.Read(bitmap => bitmap.Size) != Size.Empty)
            throw new InvalidOperationException("Previously returned textures must remain safe after the catalog is disposed.");
    }
}
