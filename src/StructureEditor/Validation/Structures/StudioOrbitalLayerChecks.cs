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
    }
}
