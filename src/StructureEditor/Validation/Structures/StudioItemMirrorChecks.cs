namespace StructureEditor;

internal static class StudioItemMirrorChecks
{
    internal static void Run()
    {
        using var catalog = new Catalog();
        var turret = new CatalogItem { Kind = "Building", DefName = "TestTurret", Width = 2, Height = 3, Rotatable = true };
        catalog.Items.AddRange([
            turret, new() { Kind = "Building", DefName = "TestDoor" },
            new() { Kind = "Terrain", DefName = "Deck" }, new() { Kind = "Roof", DefName = "TestRoof" }
        ]);
        using var canvas = new CheckCanvas
        {
            Catalog = catalog, Size = new(720, 560), Document = new(), ShowGrid = false,
            Tool = CanvasTool.Place, Brush = turret, BrushRotation = 0, BrushStuff = "Steel"
        };
        canvas.RestoreView(new(360, 280), 25);
        var axis = new Point(1, -1);
        canvas.RestoreMirrorAxis(axis);
        canvas.SetMirrorMode(SurfaceMirrorMode.FourWay);
        var history = new MP_DocumentHistory();
        canvas.BeforeChange += () => history.Snapshot(canvas.Document);

        var start = new Point(4, 3);
        using (var before = canvas.Frame())
        {
            canvas.MoveTo(start);
            using var preview = canvas.Frame();
            Point original = canvas.ClientFromCell(new(4, 3));
            Point reflected = canvas.ClientFromCell(new(-4, -4));
            Require(before.GetPixel(original.X, original.Y) != preview.GetPixel(original.X, original.Y) &&
                before.GetPixel(reflected.X, reflected.Y) != preview.GetPixel(reflected.X, reflected.Y), "Mirrored building ghosts must be visible.");
        }
        canvas.ClickCell(start);
        var placed = canvas.Document.Items.ToArray();
        Rectangle originalBounds = new(4, 2, 2, 3);
        Require(placed.Length == 4 && history.UndoCount == 1 &&
            placed.All(item => item.Stuff == "Steel"), "Placing a turret must commit all four copies with their material.");
        var expected = new[]
        {
            (originalBounds, 0), (new Rectangle(-4, 2, 2, 3), 0),
            (new Rectangle(4, -5, 2, 3), 2), (new Rectangle(-4, -5, 2, 3), 2)
        };
        Require(expected.All(copy => placed.Any(item => item.Rotation == copy.Item2 &&
            StructureDocument.Footprint(item, catalog) == copy.Item1)), "Even-width anchors must reflect whole footprints and correct facing.");

        canvas.Document = history.Undo(canvas.Document);
        Require(canvas.Document.Items.Count == 0, "Undo must remove all four turrets in one action.");
        canvas.Document = history.Redo(canvas.Document);
        canvas.Tool = CanvasTool.Select;
        canvas.SelectArea(originalBounds);
        Require(canvas.Selection.Count == 1, "The selection fixture must contain only the original turret.");
        canvas.DeleteSelected();
        Require(canvas.Document.Items.Count == 0, "Delete must include mirrors of an individual selection.");
        canvas.Document = history.Undo(canvas.Document);
        canvas.Tool = CanvasTool.Place;
        canvas.Document.Items.Add(new PlacedItem { Kind = "Terrain", DefName = "Deck", X = -4, Z = -4 });
        canvas.Document = canvas.Document;
        canvas.ClickCell(new(-4, -4), MouseButtons.Right);
        Require(canvas.Document.Items is [{ Kind: "Terrain" }], "Right clicking any part of a turret must erase its mirrors and keep the deck.");

        canvas.Document = new StructureDocument { Items = [new() { DefName = "TestDoor", X = -4, Z = -4 }] };
        canvas.ClickCell(start);
        Require(canvas.Document.Items is [{ DefName: "TestDoor" }], "An occupied reflected position must cancel the full building placement.");

        canvas.Document = new StructureDocument();
        canvas.SetMirrorMode(SurfaceMirrorMode.LeftRight);
        canvas.RestoreMirrorAxis(Point.Empty);
        canvas.SetStamp([
            new() { Kind = "Marker", DefName = "Dock", X = 2 },
            new() { Kind = "Marker", DefName = "Dock.Facing" },
            new() { Kind = "Terrain", DefName = "Deck", X = 2 }
        ]);
        Require(canvas.PlaceStamp(Point.Empty), "Pasting terrain and named anchors must support symmetry.");
        Require(canvas.Document.Items.Count == 6 && canvas.Document.Items.Any(item => item.DefName == "Dock.MirrorX.Facing" && item.X == 0),
            "A facing marker on the axis must retain its reflected named partner.");
        canvas.DeleteSelected();
        Require(canvas.Document.Items.Count == 0, "Group deletion must undo a mirrored paste without leaving a copy.");

        canvas.Document = new StructureDocument
        {
            Items = [
                new() { Kind = "Roof", DefName = "TestRoof", X = 2 },
                new() { Kind = "Roof", DefName = "TestRoof", X = -2 },
                new() { Kind = "Terrain", DefName = "Deck", X = -2 }
            ]
        };
        canvas.VisibleLayers.Add("Roof");
        canvas.EditLayer = "Roof";
        canvas.Tool = CanvasTool.Erase;
        canvas.ClickCell(new(2, 0));
        Require(canvas.Document.Items is [{ Kind: "Terrain" }], "Roof erase must mirror the roof and keep the floor below it.");

        canvas.EditLayer = null;
        canvas.RestoreMirrorAxis(new Point(1, 0));
        canvas.Document = new StructureDocument
        {
            Items = [
                new() { DefName = "TestDoor", X = 1 }, new() { DefName = "TestDoor" },
                new() { Kind = "Terrain", DefName = "Deck", X = 1 }, new() { Kind = "Terrain", DefName = "Deck" }
            ]
        };
        canvas.EraseDrag(new(1, 0), Point.Empty);
        Require(canvas.Document.Items.Count == 2 && canvas.Document.Items.All(item => item.Kind == "Terrain"),
            "An erase gesture crossing its own mirrored result must leave the lower layer intact.");
        CheckEightWay(canvas, catalog, turret);
    }

    private static void CheckEightWay(CheckCanvas canvas, Catalog catalog, CatalogItem turret)
    {
        var wall = new CatalogItem { Kind = "Building", DefName = "RotatableWall", IsWall = true, Rotatable = true };
        var fixedTurret = new CatalogItem { Kind = "Building", DefName = "FixedTurret", Width = 2, Height = 3, Rotatable = false };
        catalog.Items.AddRange([wall, fixedTurret]);
        canvas.Document = new();
        canvas.SetMirrorMode(SurfaceMirrorMode.EightWay);
        canvas.RestoreMirrorAxis(new(1, 0));
        Require(canvas.MirrorAxis is Point snapped && ((snapped.X ^ snapped.Y) & 1) == 0,
            "Octant mode must snap to a center that maps cell centers to cell centers.");
        canvas.RestoreMirrorAxis(Point.Empty);
        canvas.Tool = CanvasTool.Place;
        canvas.Brush = turret;
        canvas.ClickCell(new(6, 3));
        var diagonal = new Rectangle(2, 6, 3, 2);
        Require(canvas.Document.Items.Count == 8 && canvas.Document.Items.Any(item =>
            item.Rotation == 1 && StructureDocument.Footprint(item, catalog) == diagonal),
            "Octant placement must create eight distinct turrets and transpose footprint and facing.");
        canvas.ClickCell(diagonal.Location, MouseButtons.Right);
        Require(canvas.Document.Items.Count == 0, "Erasing a diagonal counterpart must remove the whole octant orbit.");

        canvas.Brush = fixedTurret;
        canvas.ClickCell(new(6, 3));
        Require(canvas.Document.Items.Count == 0, "A fixed rectangular asset cannot partially place an octant orbit.");
        canvas.Brush = wall;
        canvas.PaintRectangle(new Rectangle(5, 2, 1, 1));
        Require(canvas.Document.Items.Count == 8 && canvas.Document.Items.Any(item =>
            item.X == 2 && item.Z == 5 && item.Rotation == 1), "The wall brush must reflect the facing of directional walls.");
        canvas.Brush = catalog.Find("Terrain", "Deck");
        canvas.ClickCell(new(4, 4));
        Require(canvas.Document.Items.Count(item => item.Kind == "Terrain") == 4,
            "Objects directly on a diagonal should share their coinciding copies.");

        canvas.Document = new();
        canvas.SetStamp([
            new() { Kind = "Marker", DefName = "Dock", X = 6, Z = 3 },
            new() { Kind = "Marker", DefName = "Dock.Facing", X = 6, Z = 4 }
        ]);
        Require(canvas.PlaceStamp(Point.Empty) && canvas.Document.Items.Count == 16 &&
            canvas.Document.Items.Any(item => item.DefName == "Dock.MirrorDiagonal.Facing" && item.X == 4 && item.Z == 6),
            "Octant paste must retain distinct paired and correctly oriented markers.");
        canvas.DeleteSelected();
        Require(canvas.Document.Items.Count == 0, "Deleting a stamp must clean up all octant marker names.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class CheckCanvas : StructureCanvas
    {
        protected override Keys InputModifiers => Keys.None;

        internal void MoveTo(Point cell)
        {
            Point point = ClientFromCell(cell);
            OnMouseMove(new(MouseButtons.None, 0, point.X, point.Y, 0));
        }

        internal void ClickCell(Point cell, MouseButtons button = MouseButtons.Left)
        {
            Point point = ClientFromCell(cell);
            OnMouseDown(new(button, 1, point.X, point.Y, 0));
            OnMouseUp(new(button, 1, point.X, point.Y, 0));
        }

        internal void EraseDrag(Point start, Point end)
        {
            Point first = ClientFromCell(start), last = ClientFromCell(end);
            OnMouseDown(new(MouseButtons.Right, 1, first.X, first.Y, 0));
            OnMouseMove(new(MouseButtons.Right, 0, last.X, last.Y, 0));
            OnMouseUp(new(MouseButtons.Right, 1, last.X, last.Y, 0));
        }

        internal Bitmap Frame()
        {
            var frame = new Bitmap(Width, Height);
            using Graphics g = Graphics.FromImage(frame);
            g.Clear(BackColor);
            OnPaint(new(g, ClientRectangle));
            return frame;
        }
    }
}
