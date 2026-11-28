namespace StructureEditor;

internal static class StudioZoomPreviewChecks
{
    internal static void Run()
    {
        using var catalog = new Catalog();
        var floor = new CatalogItem { Kind = "Terrain", DefName = "Deck" };
        var trim = new CatalogItem { Kind = "Terrain", DefName = "Trim" };
        catalog.Items.AddRange([floor, trim]);
        using var canvas = new CheckCanvas { Catalog = catalog, Document = new(), Size = new(600, 460), Brush = floor };
        canvas.PaintRectangle(new Rectangle(-10, -8, 21, 17));
        canvas.RestoreView(new(300, 230), 11.5f);
        Point anchor = new(250, 195);
        var initial = canvas.CaptureView();
        for (int i = 0; i < 12; i++)
        {
            canvas.Wheel(anchor, i % 2 == 0 ? 120 : -120);
            using var frame = canvas.Frame();
        }
        if (canvas.ZoomPreviewBuildCount != 2)
            throw new InvalidOperationException("Continuous zoom must reuse both grid representations across the visibility threshold.");

        var final = canvas.CaptureView();
        if (Math.Abs((initial.Origin.X - anchor.X) / initial.Scale - (final.Origin.X - anchor.X) / final.Scale) > .001f ||
            Math.Abs((initial.Origin.Y - anchor.Y) / initial.Scale - (final.Origin.Y - anchor.Y) / final.Scale) > .001f)
            throw new InvalidOperationException("Continuous zoom must preserve the cursor's world location.");

        canvas.FinishZoomPreview();
        using (var settled = canvas.Frame()) { }
        if (canvas.ZoomPreviewBuildCount != 2)
            throw new InvalidOperationException("The final exact draw must bypass the zoom preview.");
        canvas.Brush = trim;
        canvas.PaintRectangle(new Rectangle(0, 0, 1, 1));
        canvas.Wheel(anchor, -120);
        using (var edited = canvas.Frame()) { }
        if (canvas.ZoomPreviewBuildCount != 3)
            throw new InvalidOperationException("Editing the layout must discard the previous zoom representations.");
        canvas.Wheel(anchor, -960);
        using (var expanded = canvas.Frame()) { }
        if (canvas.ZoomPreviewBuildCount != 4)
            throw new InvalidOperationException("Zooming out beyond the cached world must build a new representation.");
    }

    private sealed class CheckCanvas : StructureCanvas
    {
        internal void Wheel(Point point, int delta) =>
            OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, point.X, point.Y, delta));

        internal Bitmap Frame()
        {
            var frame = new Bitmap(Width, Height);
            using Graphics graphics = Graphics.FromImage(frame);
            graphics.Clear(BackColor);
            OnPaint(new PaintEventArgs(graphics, ClientRectangle));
            return frame;
        }
    }
}
