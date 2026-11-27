using System.Xml.Linq;

namespace StructureEditor;

internal static class StudioOrbitalLayerChecks
{
    internal static void Run()
    {
        using var catalog = new Catalog();
        catalog.Items.AddRange([
            new() { Kind = "Terrain", DefName = "Deck" },
            new() { Kind = "Roof", DefName = "RoofConstructed", Rotatable = false },
            new() { Kind = "Building", DefName = "Hull", IsAirtight = true }
        ]);
        var document = new StructureDocument { DefName = "SE_OrbitalLayers" };
        document.Items.AddRange([
            new() { Kind = "Terrain", DefName = "Deck" },
            new() { Kind = "Roof", DefName = "RoofConstructed" },
            new() { Kind = "Marker", DefName = "Dock" },
            new() { Kind = "Marker", DefName = "Dock.Facing", Z = -2 }
        ]);
        foreach (Point boundary in new Point[] { new(0, 1), new(0, -1), new(-1, 0), new(1, 0) })
            document.Items.Add(new PlacedItem { DefName = "Hull", X = boundary.X, Z = boundary.Y });

        var xml = FrameworkCodec.Export(document, catalog);
        var imported = FrameworkCodec.Import(xml, catalog);
        if (imported.Items.Count != document.Items.Count || imported.Validate(catalog).Count != 0
            || !XNode.DeepEquals(xml, FrameworkCodec.Export(imported, catalog)))
            throw new InvalidOperationException("Roof layers and named markers failed to round-trip.");

        using var canvas = new StructureCanvas { Catalog = catalog, Document = imported };
        if (canvas.FindExposedDeck().Count != 0)
            throw new InvalidOperationException("An airtight roofed cell was marked exposed.");

        canvas.Document.Items.RemoveAll(item => item.Kind == "Roof");
        canvas.Document = imported;
        if (!canvas.FindExposedDeck().SetEquals([Point.Empty]))
            throw new InvalidOperationException("A missing roof failed to expose its deck.");

        canvas.VisibleLayers.Add("Roof");
        canvas.Brush = catalog.Find("Roof", "RoofConstructed");
        canvas.PaintRectangle(new Rectangle(0, 0, 1, 1));
        if (canvas.FindExposedDeck().Count != 0 || canvas.Document.Items.Count != document.Items.Count)
            throw new InvalidOperationException("Roof painting interfered with the deck, wall, or markers.");

        canvas.EditLayer = "Marker";
        canvas.SelectArea(new Rectangle(0, 0, 1, 1));
        canvas.RenameSelectedMarker("Entry");
        if (!imported.Items.Any(item => item.Kind == "Marker" && item.DefName == "Entry.Facing" && item.Z == -2))
            throw new InvalidOperationException("Renaming a marker failed to preserve its facing partner.");

        var floor = new CatalogItem { Kind = "Terrain", DefName = "Trim" };
        catalog.Items.Add(floor);
        var brushLayout = new StructureDocument { DefName = "SE_SurfaceBrushes" };
        canvas.Document = brushLayout;
        canvas.Brush = floor;
        canvas.Tool = CanvasTool.RectangleOutline;
        canvas.PaintRectangle(new Rectangle(0, 0, 5, 5));
        if (brushLayout.Items.Count != 16 || brushLayout.Items.Any(item => item.X == 2 && item.Z == 2))
            throw new InvalidOperationException("The outline brush filled the rectangle interior.");
        canvas.Tool = CanvasTool.Fill;
        canvas.Brush = catalog.Find("Terrain", "Deck");
        canvas.FillSurface(new Point(2, 2));
        if (brushLayout.Items.Count != 25 || brushLayout.Items.Count(item => item.DefName == "Deck") != 9)
            throw new InvalidOperationException("Fill escaped the boundary or left gaps.");

        CheckShapeTools(catalog, floor);
        CheckZoomCaches(catalog, floor);
    }

    private static void CheckZoomCaches(Catalog catalog, CatalogItem floor)
    {
        var layout = new StructureDocument();
        layout.Items.Add(new() { Kind = "Terrain", DefName = "Deck", X = 2, Z = 2 });
        layout.Items.Add(new() { Kind = "Terrain", DefName = "Deck", X = 32, Z = 2 });
        using var canvas = new BrushCheckCanvas { Catalog = catalog, Document = layout, Size = new(600, 460), ShowGrid = false };
        canvas.Tool = CanvasTool.Select;
        canvas.Brush = floor;
        using var frame = new Bitmap(canvas.Width, canvas.Height);
        void Render(float scale)
        {
            canvas.RestoreView(new(300, 230), scale);
            canvas.Render(frame);
        }
        Render(4); Render(6);
        int warmed = canvas.TerrainCacheBuildCount;
        Render(4); Render(6);
        if (warmed != 4 || canvas.TerrainCacheBuildCount != warmed)
            throw new InvalidOperationException("Switching back to an already rendered zoom density rebuilt terrain.");
        canvas.PaintRectangle(new(2, 2, 1, 1));
        Render(4); Render(6);
        if (canvas.TerrainCacheBuildCount != warmed + 2)
            throw new InvalidOperationException("Repainting failed to invalidate the modified area at both zoom densities.");
    }

    private static void CheckShapeTools(Catalog catalog, CatalogItem floor)
    {
        using var canvas = new BrushCheckCanvas { Catalog = catalog, Document = new StructureDocument(), Size = new(700, 500) };
        canvas.Brush = floor;
        canvas.GoToOrigin();
        var history = new MP_DocumentHistory();
        int commits = 0;
        canvas.BeforeChange += () => history.Snapshot(canvas.Document);
        canvas.Changed += () => commits++;
        var center = new Point(0, 0);
        Point start = new(-4, -4), end = new(4, 1);
        var circle = SurfaceStroke.Build(CanvasTool.CircleOutline, start, end);
        if (circle.Bounds.Size != new Size(9, 9) || circle.CellCount == 0 ||
            circle.Strips.Any(s => s.Contains(center)))
            throw new InvalidOperationException("The empty circle lost its equal sides or open center.");
        canvas.Tool = CanvasTool.CircleOutline;
        canvas.Drag(start, end, finish: false);
        if (canvas.Document.Items.Count != 0 || history.UndoCount != 0)
            throw new InvalidOperationException("The preview modified the structure before the drag ended.");
        canvas.FinishDrag(end);
        if (commits != 1 || history.UndoCount != 1 ||
            !canvas.Document.Items.Select(i => new Point(i.X, i.Z)).ToHashSet()
                .SetEquals(circle.Strips.SelectMany(s => s.GetCells())))
            throw new InvalidOperationException("The displayed circle and its committed cells differ.");
        canvas.Document = history.Undo(canvas.Document);
        if (canvas.Document.Items.Count != 0)
            throw new InvalidOperationException("Undo left part of the shape behind.");

        foreach (var (filled, outlined) in new (CanvasTool, CanvasTool)[]
        {
            (CanvasTool.Ellipse, CanvasTool.EllipseOutline), (CanvasTool.Diamond, CanvasTool.DiamondOutline),
            (CanvasTool.Triangle, CanvasTool.TriangleOutline)
        })
        {
            var surface = SurfaceStroke.Build(filled, new(5, 4), new(-5, -3));
            var outline = SurfaceStroke.Build(outlined, new(5, 4), new(-5, -3));
            var members = surface.Strips.SelectMany(s => s.GetCells()).ToHashSet();
            if (!outline.Strips.SelectMany(s => s.GetCells()).All(members.Contains) ||
                outline.CellCount >= surface.CellCount)
                throw new InvalidOperationException("A hollow shape did not preserve its filled outline.");
        }
        canvas.VisibleLayers.Add("Roof");
        canvas.Brush = catalog.Find("Roof", "RoofConstructed");
        canvas.Tool = CanvasTool.Checkerboard;
        canvas.Drag(new(-2, -2), new(2, 2), finish: true);
        if (canvas.Document.Items.Count != 13 || canvas.Document.Items.Any(i => i.Kind != "Roof" || (i.X + i.Z) % 2 != 0))
            throw new InvalidOperationException("The checkerboard escaped its chosen layer or parity.");
    }

    private sealed class BrushCheckCanvas : StructureCanvas
    {
        protected override Keys InputModifiers => Keys.None;

        internal void Drag(Point start, Point end, bool finish)
        {
            var a = ClientFromCell(start);
            var b = ClientFromCell(end);
            OnMouseDown(new(MouseButtons.Left, 1, a.X, a.Y, 0));
            OnMouseMove(new(MouseButtons.Left, 0, b.X, b.Y, 0));
            if (finish) FinishDrag(end);
        }

        internal void FinishDrag(Point end)
        {
            var b = ClientFromCell(end);
            OnMouseUp(new(MouseButtons.Left, 1, b.X, b.Y, 0));
        }

        internal void Render(Bitmap frame)
        {
            using var graphics = Graphics.FromImage(frame);
            OnPaint(new(graphics, new Rectangle(Point.Empty, frame.Size)));
        }
    }
}
