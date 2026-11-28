namespace StructureEditor;

internal static class StudioZoomPreviewChecks
{
    internal static void Run()
    {
        using var catalog = new Catalog();
        var floor = new CatalogItem { Kind = "Terrain", DefName = "Deck" };
        var trim = new CatalogItem { Kind = "Terrain", DefName = "Trim", Color = Color.Orange };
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

        canvas.RestoreView(new(300, 230), 32);
        int captures = canvas.ZoomPreviewBuildCount;
        for (int i = 0; i < 8; i++)
        {
            canvas.Wheel(anchor, 120);
            using var frame = canvas.Frame();
        }
        if (canvas.ZoomPreviewBuildCount < captures + 2)
            throw new InvalidOperationException("Large zoom-in changes must refresh the source resolution.");

        canvas.RefreshTextures();
        canvas.RestoreView(new(300, 230), 24);
        using (var exact = canvas.Frame()) { }
        captures = canvas.ZoomPreviewBuildCount;
        canvas.Wheel(anchor, 120);
        using (var reused = canvas.Frame()) { }
        if (canvas.ZoomPreviewBuildCount != captures)
            throw new InvalidOperationException("The first zoom-in step should reuse the exact frame when it fits.");

        CheckPan(catalog, floor, trim);
    }

    private static void CheckPan(Catalog catalog, CatalogItem floor, CatalogItem trim)
    {
        using var canvas = new CheckCanvas
        {
            Catalog = catalog, Document = new(), Size = new(480, 360), Brush = floor, ShowGrid = false
        };
        canvas.PaintRectangle(new Rectangle(-7, -6, 13, 12));
        canvas.Brush = trim;
        canvas.PaintRectangle(new Rectangle(-2, -3, 3, 2));
        canvas.Brush = null;
        canvas.RestoreView(new(240, 180), 24);
        using (var baseline = canvas.Frame()) { }
        var start = new Point(100, 160);
        canvas.BeginPan(start);
        canvas.DragPan(new(112, 150));
        using (var first = canvas.Frame()) { }
        canvas.DragPan(new(126, 146));
        using (var next = canvas.Frame()) { }
        if (canvas.PanPreviewBuildCount != 1 || canvas.PanPreviewScrollCount != 1)
            throw new InvalidOperationException("Nearby middle-button moves must reuse the full-resolution pan frame.");

        var end = new Point(237, 115);
        canvas.DragPan(end);
        using var dragging = canvas.Frame();
        if (canvas.PanPreviewBuildCount != 1 || canvas.PanPreviewScrollCount != 2)
            throw new InvalidOperationException("Panning beyond the margin must draw only newly uncovered strips.");
        canvas.ReleasePan(end);
        canvas.RefreshTextures();
        using var settled = canvas.Frame();
        for (int y = 12; y < settled.Height - 12; y += 11)
            for (int x = 12; x < settled.Width - 12; x += 11)
            {
                var cached = dragging.GetPixel(x, y);
                var exact = settled.GetPixel(x, y);
                // GDI+ can sample single-pixel tile outlines slightly differently at a raster crop.
                if (cached.A != exact.A || Math.Abs(cached.R - exact.R) > 8 ||
                    Math.Abs(cached.G - exact.G) > 8 || Math.Abs(cached.B - exact.B) > 8)
                    throw new InvalidOperationException(
                        $"Pan-cache translation differs at ({x}, {y}): {cached} vs {exact}.");
            }
    }

    private sealed class CheckCanvas : StructureCanvas
    {
        internal void Wheel(Point point, int delta) =>
            OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, point.X, point.Y, delta));
        internal void BeginPan(Point point) => OnMouseDown(new MouseEventArgs(MouseButtons.Middle, 1, point.X, point.Y, 0));
        internal void DragPan(Point point) => OnMouseMove(new MouseEventArgs(MouseButtons.Middle, 0, point.X, point.Y, 0));
        internal void ReleasePan(Point point) => OnMouseUp(new MouseEventArgs(MouseButtons.Middle, 1, point.X, point.Y, 0));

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
