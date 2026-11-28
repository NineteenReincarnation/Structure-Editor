using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace StructureEditor;

public partial class StructureCanvas
{
    private const int OverviewSpriteLimit = 512;
    private const int OverviewSpriteMaxSize = 96;
    private readonly record struct OverviewSprite(Bitmap Texture, Rectangle Source, Size Size, int Color);
    private readonly Dictionary<OverviewSprite, Bitmap> overviewSprites = new();

    private void ClearOverviewSprites()
    {
        foreach (var image in overviewSprites.Values) image.Dispose();
        overviewSprites.Clear();
    }

    private bool DrawOverviewSprite(Graphics graphics, Bitmap texture, Rectangle source, RectangleF bounds, Color color)
    {
        Rectangle pixels = Rectangle.FromLTRB((int)MathF.Round(bounds.Left), (int)MathF.Round(bounds.Top),
            (int)MathF.Round(bounds.Right), (int)MathF.Round(bounds.Bottom));
        if (pixels.Width < 1 || pixels.Height < 1 ||
            pixels.Width > OverviewSpriteMaxSize || pixels.Height > OverviewSpriteMaxSize)
            return false;

        var key = new OverviewSprite(texture, source, pixels.Size, color.ToArgb());
        if (!overviewSprites.TryGetValue(key, out Bitmap image))
        {
            if (overviewSprites.Count >= OverviewSpriteLimit) ClearOverviewSprites();
            image = new Bitmap(pixels.Width, pixels.Height, PixelFormat.Format32bppPArgb);
            try
            {
                using var render = Graphics.FromImage(image);
                render.InterpolationMode = InterpolationMode.Bilinear;
                DrawTinted(render, texture, new RectangleF(0, 0, image.Width, image.Height), source, color, 1);
            }
            catch { image.Dispose(); throw; }
            overviewSprites.Add(key, image);
        }
        graphics.DrawImageUnscaled(image, pixels.Location);
        return true;
    }
}
