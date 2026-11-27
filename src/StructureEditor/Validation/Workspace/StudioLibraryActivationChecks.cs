using System.Reflection;
using System.Xml.Linq;
using W = System.Windows;
using WC = System.Windows.Controls;
using WM = System.Windows.Media;
using WA = System.Windows.Media.Animation;

namespace StructureEditor;

internal static class StudioLibraryActivationChecks
{
    internal static void Run()
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        string root = Path.Combine(Path.GetTempPath(), "StructureEditor-Library-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        const string firstId = "SE_LibraryActivationA", nextId = "SE_LibraryActivationB";
        string firstPath = Path.Combine(root, firstId + ".structure.json");
        string nextPath = Path.Combine(root, nextId + ".structure.json");
        string xmlPath = Path.Combine(root, firstId + ".xml");
        var originalPaths = Program.Paths;
        try
        {
            Program.Paths = new StudioPaths { SaveDirectory = root, AutoLoadActiveMods = false };
            using var catalog = new Catalog();
            using var form = new MainForm();
            form.BindForChecks(catalog, new StructureDocument());
            var canvas = (StructureCanvas)typeof(MainForm).GetField("canvas", hidden)!.GetValue(form);
            var first = new StructureDocument { DefName = firstId, Label = "第一个结构" };
            first.Items.Add(new PlacedItem { Kind = "Terrain", DefName = "TestDeck", X = 3 });
            first.Save(firstPath);
            new XDocument(first.ToXml()).Save(xmlPath);
            File.SetLastWriteTimeUtc(xmlPath, DateTime.UtcNow.AddMinutes(-1));
            new StructureDocument { DefName = nextId, Label = "第二个结构" }.Save(nextPath);

            typeof(MainForm).GetMethod("MP_ReloadLibrary", hidden)!.Invoke(form, null);
            var library = (MP_FluidStructureLibrary)typeof(MainForm).GetField("MP_structureView", hidden)!.GetValue(form);
            var rows = (Dictionary<string, WC.Border>)typeof(MP_FluidStructureLibrary)
                .GetField("leafRows", hidden)!.GetValue(library);
            var entry = (MP_StructureViewEntry)rows[firstId].Tag;
            if (entry.File != firstPath || entry.XmlFile != xmlPath)
                throw new InvalidOperationException("Structure library did not pair the editable project with its XML.");

            var fill = (WM.SolidColorBrush)rows[firstId].Background;
            fill.BeginAnimation(WM.SolidColorBrush.ColorProperty,
                new WA.ColorAnimation(WM.Colors.Black, WM.Colors.Black, new W.Duration(TimeSpan.FromSeconds(2))));
            library.ActivateEntry(entry);
            if (canvas.Document.DefName != firstId || canvas.Document.Items.Single().X != 3
                || fill.HasAnimatedProperties || fill.Color != MP_StudioTheme.WpfColor(MP_StudioTheme.Active))
                throw new InvalidOperationException("Activating a library row did not open the structure and show a legible selection.");

            canvas.SelectAll();
            canvas.MoveSelected(2, 0);
            library.ActivateEntry((MP_StructureViewEntry)rows[nextId].Tag);
            if (canvas.Document.DefName != nextId)
                throw new InvalidOperationException("Activating another library row did not switch documents.");
            library.ActivateEntry(entry);
            if (canvas.Document.Items.Single().X != 5 || Program.Paths.OpenDocuments.Count != 2)
                throw new InvalidOperationException("Reopening a selected structure lost unsaved edits or duplicated its tab.");

            canvas.Document.Items.Add(new PlacedItem { Kind = "Roof", DefName = "RoofConstructed", X = 5 });
            canvas.Document.Items.Add(new PlacedItem { Kind = "Marker", DefName = "Dock", X = 5 });
            bool saved = (bool)typeof(MainForm).GetMethod("SaveDocument", hidden)!.Invoke(form, [false]);
            var reopened = StructureDocument.Load(xmlPath, catalog);
            if (!saved || !reopened.Items.Any(item => item.Kind == "Roof") ||
                !reopened.Items.Any(item => item.Kind == "Marker") ||
                StructureDocument.Load(firstPath).Items.Single().X != 3)
                throw new InvalidOperationException("Saving a legacy project must update one canonical XML with its roof and markers.");
        }
        finally
        {
            Program.Paths = originalPaths;
            File.Delete(firstPath);
            File.Delete(xmlPath);
            File.Delete(nextPath);
            Directory.Delete(root);
        }
    }
}
