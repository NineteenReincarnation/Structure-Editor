using System.Xml.Linq;

namespace StructureEditor;

internal static class StudioOrbitalLayerChecks
{
    internal static void CheckPlatformPreview(Catalog catalog, string folder, Action<bool, string> need)
    {
        var platform = catalog.Find("Terrain", "MechanoidPlatform");
        var space = catalog.Find("Terrain", "Space");
        need(platform?.PlatformEdges?.Loop.Length > 0 && space?.DontRenderTerrain == true,
            "Odyssey platform edge textures and invisible terrain are available in the catalog");

        var layout = new StructureDocument { DefName = "SE_PlatformPreview" };
        for (int z = -2; z <= 4; z++)
            for (int x = -4; x <= 4; x++)
                if (!(x == -1 && z is >= 0 and <= 2) && !(z == 0 && x is >= 0 and <= 2))
                    layout.Items.Add(new() { Kind = "Terrain", DefName = platform.DefName, X = x, Z = z });

        using var canvas = new BrushCheckCanvas { Catalog = catalog, Document = layout, Size = new(640, 560), ShowGrid = false };
        canvas.RestoreView(new(320, 330), 32);
        using var before = new Bitmap(canvas.Width, canvas.Height);
        canvas.Render(before);
        Point hole = canvas.ClientFromCell(new(1, 0));
        Point deck = canvas.ClientFromCell(new(1, 1));
        var holeTop = new Rectangle(hole.X - 12, hole.Y - 14, 24, 18);
        var deckBottom = new Rectangle(deck.X - 12, deck.Y + 6, 24, 9);
        bool Differs(Bitmap a, Bitmap b, Rectangle area)
        {
            for (int y = area.Top; y < area.Bottom; y++)
                for (int x = area.Left; x < area.Right; x++)
                    if (a.GetPixel(x, y) != b.GetPixel(x, y)) return true;
            return false;
        }

        using var flat = new Bitmap(canvas.Width, canvas.Height);
        canvas.ShowPlatformEdges = false;
        canvas.Render(flat);
        need(Differs(before, flat, deckBottom), "The rim appears on the deck next to an L-shaped notch");
        need(Differs(before, flat, holeTop), "The native platform face hangs into the open notch");

        canvas.ShowPlatformEdges = true;
        int rasterBuilds = canvas.TerrainCacheBuildCount;
        canvas.ApplyDecodedTextures();
        using (var refreshed = new Bitmap(canvas.Width, canvas.Height)) canvas.Render(refreshed);
        need(canvas.TerrainCacheBuildCount == rasterBuilds,
            "A texture notification without a pending terrain dependency reuses the terrain raster");
        canvas.Brush = space;
        canvas.PaintRectangle(new(1, 0, 1, 1));
        canvas.Brush = null;
        using var explicitSpace = new Bitmap(canvas.Width, canvas.Height);
        canvas.Render(explicitSpace);
        need(!Differs(before, explicitSpace, holeTop), "Explicit Space renders like an unpainted notch");

        canvas.Brush = platform;
        canvas.PaintRectangle(new(-1, 0, 1, 3));
        canvas.PaintRectangle(new(0, 0, 3, 1));
        canvas.Brush = null;
        using var filled = new Bitmap(canvas.Width, canvas.Height);
        canvas.Render(filled);
        need(!Differs(flat, filled, deckBottom), "Filling the notch removes the rim across terrain chunks");
        before.Save(Path.Combine(folder, "orbital-platform-edges.png"));
    }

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
        CheckMirroredStrokes(catalog, floor);
        CheckWallBrush(catalog);
        CheckZoomCaches(catalog, floor);
    }

    private static void CheckWallBrush(Catalog catalog)
    {
        var wall = new CatalogItem { Kind = "Building", DefName = "Wall", IsWall = true, MaterialCategories = ["Metallic"] };
        catalog.Items.AddRange([
            wall,
            new() { Kind = "Building", DefName = "Door" },
            new() { Kind = "Building", DefName = "Core", Width = 3, Height = 3 }
        ]);
        var layout = new StructureDocument
        {
            Items = [
                new() { DefName = "Door", X = 2, Z = 1 },
                new() { DefName = "Core", X = -4, Z = 1 },
                new() { Kind = "Terrain", DefName = "Deck", X = 1, Z = 1 }
            ]
        };
        using var canvas = new BrushCheckCanvas { Catalog = catalog, Document = layout, Size = new(600, 460), ShowGrid = false };
        canvas.RestoreView(new(300, 230), 25);
        canvas.RestoreMirrorAxis(Point.Empty);
        canvas.SetMirrorMode(SurfaceMirrorMode.LeftRight);
        canvas.Brush = wall;
        canvas.BrushStuff = "Steel";
        canvas.Tool = CanvasTool.Line;
        var history = new MP_DocumentHistory();
        canvas.BeforeChange += () => history.Snapshot(canvas.Document);
        canvas.Drag(new(1, 1), new(4, 1), finish: false);
        using var preview = new Bitmap(canvas.Width, canvas.Height);
        canvas.Render(preview);
        Point doorPixel = canvas.ClientFromCell(new(2, 1));
        Point wallPixel = canvas.ClientFromCell(new(3, 1));
        Color blocked = preview.GetPixel(doorPixel.X, doorPixel.Y);
        Color free = preview.GetPixel(wallPixel.X, wallPixel.Y);
        if (blocked.R <= blocked.G || free.G <= free.R || canvas.Document.Items.Count != 3)
            throw new InvalidOperationException("Wall brush preview must distinguish blocked and free cells before painting.");
        canvas.FinishDrag(new(4, 1));
        var placed = layout.Items.Where(item => item.DefName == "Wall").ToArray();
        if (!placed.Select(item => item.X).ToHashSet().SetEquals(new[] { -2, -1, 1, 3, 4 }) ||
            placed.Any(item => item.Z != 1 || item.Stuff != "Steel") ||
            layout.Items.Count != 8 || history.UndoCount != 1)
            throw new InvalidOperationException("Mirrored wall brush must preserve the material, floor and occupied cells in one edit.");
        canvas.Document = history.Undo(canvas.Document);
        if (canvas.Document.Items.Count != 3)
            throw new InvalidOperationException("Undo did not restore the entire wall stroke.");

        canvas.Document = new StructureDocument();
        canvas.SetMirrorMode(SurfaceMirrorMode.Off);
        canvas.Tool = CanvasTool.RectangleOutline;
        canvas.Drag(new(-2, -2), new(2, 2), finish: true);
        if (canvas.Document.Items.Count != 16)
            throw new InvalidOperationException("The empty rectangle brush must place walls only on its outline.");
        canvas.Tool = CanvasTool.Fill;
        canvas.FillSurface(Point.Empty);
        if (canvas.Document.Items.Count != 25)
            throw new InvalidOperationException("The wall fill brush must stay inside the closed outline.");
    }

    private static void CheckMirroredStrokes(Catalog catalog, CatalogItem floor)
    {
        foreach (CanvasTool tool in new[] { CanvasTool.Rectangle, CanvasTool.EllipseOutline, CanvasTool.Checkerboard })
            foreach (SurfaceMirrorMode mode in new[] { SurfaceMirrorMode.LeftRight, SurfaceMirrorMode.UpDown, SurfaceMirrorMode.FourWay, SurfaceMirrorMode.EightWay })
            {
                var mirror = new SurfaceMirror(mode, mode == SurfaceMirrorMode.EightWay ? new(1, -1) : new(1, -2));
                var original = SurfaceStroke.Build(tool, new(-3, -3), new(4, 1));
                var source = Cells(original);
                var expected = source.Concat(mirror.Reflections().SelectMany(reflection =>
                    source.Select(cell => mirror.Reflect(cell, reflection)))).ToHashSet();
                var expanded = mirror.Expand(original);
                var actual = Cells(expanded);
                if (actual.Length != expanded.CellCount || actual.Length != expected.Count || !expected.SetEquals(actual))
                    throw new InvalidOperationException("Mirror geometry did not preserve every cell exactly once.");
            }

        var layout = new StructureDocument();
        layout.Items.AddRange([
            new() { Kind = "Terrain", DefName = "Deck", X = -11, Z = -8 },
            new() { Kind = "Terrain", DefName = "Deck", X = 12, Z = 8 },
            new() { Kind = "Terrain", DefName = "Deck", X = 5, Z = 4 }
        ]);
        using var canvas = new BrushCheckCanvas { Catalog = catalog, Document = layout, Size = new(700, 500), ShowGrid = false };
        canvas.RestoreView(new(350, 250), 25);
        canvas.Brush = floor;
        canvas.Tool = CanvasTool.Circle;
        canvas.SetMirrorMode(SurfaceMirrorMode.FourWay);
        if (canvas.MirrorAxis != new Point(1, 0))
            throw new InvalidOperationException("An even-width layout needs a mirror guide between cells.");
        var history = new MP_DocumentHistory();
        canvas.BeforeChange += () => history.Snapshot(canvas.Document);
        var start = new Point(5, 4);
        var end = new Point(7, 5);
        canvas.CurrentModifiers = Keys.Control;
        canvas.Drag(start, end, finish: false);
        using var frame = new Bitmap(canvas.Width, canvas.Height);
        canvas.Render(frame);
        var copies = new Point[] { new(5, -4), new(-4, 4), new(-4, -4) };
        if (layout.Items.Count != 3 || history.UndoCount != 0 || copies.Any(cell =>
            {
                Point pixel = canvas.ClientFromCell(cell);
                return frame.GetPixel(pixel.X, pixel.Y).A == 0;
            }))
            throw new InvalidOperationException("Mirror preview did not show each copy before drawing.");
        canvas.FinishDrag(end);
        var painted = layout.Items.Where(item => item.DefName == floor.DefName).Select(item => new Point(item.X, item.Z)).ToHashSet();
        if (!copies.All(painted.Contains) || !painted.Contains(new Point(3, 4)) ||
            history.UndoCount != 1 || canvas.Tool != CanvasTool.Circle)
            throw new InvalidOperationException("Ctrl did not draw from the clicked center as one mirrored gesture.");

        canvas.CurrentModifiers = Keys.None;
        canvas.Drag(start, new(8, 7), finish: true, clicks: 2);
        if (history.UndoCount != 2 || canvas.Tool != CanvasTool.Circle ||
            !layout.Items.Any(item => item.X == 8 && item.Z == 6 && item.DefName == floor.DefName))
            throw new InvalidOperationException("A rapid second drag switched away from the chosen brush.");
        canvas.Document = history.Undo(canvas.Document);
        if (canvas.MirrorAxis != new Point(1, 0) ||
            !painted.SetEquals(canvas.Document.Items.Where(item => item.DefName == floor.DefName).Select(item => new Point(item.X, item.Z))))
            throw new InvalidOperationException("Undo did not restore the whole preceding mirrored gesture.");
        canvas.Tool = CanvasTool.Hand;
        canvas.StartMirrorAxisPick();
        canvas.ClickAt(new(413, 288));
        if (canvas.MirrorAxis != new Point(5, -3) || canvas.Tool != CanvasTool.Hand)
            throw new InvalidOperationException("A manual axis did not snap to the half-cell while the hand tool was active.");

        static Point[] Cells(SurfaceStroke stroke)
        {
            Rectangle coverage = stroke.MirrorFrames.Aggregate(stroke.Bounds, Rectangle.Union);
            return (stroke.Alternating ? stroke.CheckedStrips(coverage) : stroke.Strips)
                .SelectMany(strip => strip.GetCells()).ToArray();
        }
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
        internal Keys CurrentModifiers;
        protected override Keys InputModifiers => CurrentModifiers;

        internal void Drag(Point start, Point end, bool finish, int clicks = 1)
        {
            var a = ClientFromCell(start);
            var b = ClientFromCell(end);
            OnMouseDown(new(MouseButtons.Left, clicks, a.X, a.Y, 0));
            OnMouseMove(new(MouseButtons.Left, 0, b.X, b.Y, 0));
            if (finish) FinishDrag(end);
        }

        internal void FinishDrag(Point end)
        {
            var b = ClientFromCell(end);
            OnMouseUp(new(MouseButtons.Left, 1, b.X, b.Y, 0));
        }

        internal void ClickAt(Point pixel)
        {
            OnMouseDown(new(MouseButtons.Left, 1, pixel.X, pixel.Y, 0));
            OnMouseUp(new(MouseButtons.Left, 1, pixel.X, pixel.Y, 0));
        }

        internal void Render(Bitmap frame)
        {
            using var graphics = Graphics.FromImage(frame);
            OnPaint(new(graphics, new Rectangle(Point.Empty, frame.Size)));
        }
    }
}
