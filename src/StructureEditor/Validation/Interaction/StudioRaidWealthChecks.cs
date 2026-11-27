using W = System.Windows;
using WC = System.Windows.Controls;
using Store = StructureEditor.Compatibility.MP_RaidWealthStore;

namespace StructureEditor;

internal static class StudioRaidWealthChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("StructureEditorRaidWealth-");
        try { CheckStore(folder.FullName); }
        finally
        {
            foreach (var file in folder.GetFiles()) file.Delete();
            folder.Delete();
        }
        CheckAxis();
        CheckView();
    }

    private static void CheckStore(string folder)
    {
        var store = new Store(folder);
        const string legacy = """
            <SettingsBlock><ModSettings><MP_RaidWealthThresholds>
              <keys><li>First</li><li>Second</li><li>Beyond</li></keys>
              <values><li>10000</li><li>10000</li><li>120000</li></values>
            </MP_RaidWealthThresholds><OtherSetting>True</OtherSetting></ModSettings></SettingsBlock>
            """;
        string legacyFile = Path.Combine(folder, "Mod_Workshop_MechProtocolMod.xml");
        File.WriteAllText(legacyFile, legacy);
        var baseline = store.Load();
        Need(baseline.Count == 3 && baseline["First"] == 100_000 && baseline["Beyond"] == 1_200_000,
            "Legacy thresholds must migrate the old scale and preserve high or missing units.");
        var draft = new Dictionary<string, long>(baseline) { ["Second"] = 102_501 };
        store.Save(draft, baseline);
        Need(Store.Same(store.Load(), draft) && File.ReadAllText(legacyFile) == legacy,
            "Saving an exact threshold must preserve the unrelated legacy settings.");
        try
        {
            store.Save(baseline, baseline);
            throw new InvalidOperationException("An out-of-date draft replaced newer raid thresholds.");
        }
        catch (IOException) { }
        store.Save(new Dictionary<string, long>(), draft);
        Need(store.Load().Count == 0, "A saved empty file must override the nonempty legacy settings.");
    }

    private static void CheckAxis()
    {
        var axis = new MP_RaidWealthAxis();
        var size = new W.Size(380, 160);
        axis.Measure(size);
        axis.Arrange(new W.Rect(size));
        axis.ShowAmounts(Enumerable.Repeat(100_000L, 30)
            .Concat(Enumerable.Range(81, 30).Select(value => 1000L * value))
            .Append(1_200_000L), 100_000, 100_000);
        var markers = axis.Children.OfType<WC.Button>().ToArray();
        var ten = markers.Single(button => (string)button.Content == "10w\n31 台");
        Need(markers.Any(button => (string)button.Content == "100w+\n1 台"),
            "Out-of-range wealth must remain visible alongside the main axis.");
        (long First, long Last) opened = default;
        axis.BandSelected += (first, last) => opened = (first, last);
        ten.RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        Need(opened == (100_000, 100_000), "The dense 10w marker must remain an exact selectable group.");
        foreach (var row in markers.GroupBy(WC.Canvas.GetTop))
        {
            double right = 0;
            foreach (WC.Button button in row.OrderBy(WC.Canvas.GetLeft))
            {
                double left = WC.Canvas.GetLeft(button);
                Need(left >= right && left + button.Width <= size.Width, "Wealth marker labels must not overlap or clip.");
                right = left + button.Width;
            }
        }
    }

    private static void CheckView()
    {
        var baseline = new Dictionary<string, long> { ["First"] = 100_000, ["Second"] = 100_000, ["Other"] = 110_000 };
        IReadOnlyDictionary<string, long> saved = null;
        bool closed = false;
        var view = new MP_RaidWealthView(null, baseline, values => saved = new Dictionary<string, long>(values), "", () => closed = true);
        var size = new W.Size(715, 505);
        view.Measure(size);
        view.Arrange(new W.Rect(size));
        view.UpdateLayout();
        var controls = Descendants(view).ToArray();
        Need(controls.OfType<WC.TextBlock>().Any(text => text.Text == "10w 档 · 2 台"), "The view must open the 10w list.");
        var input = controls.OfType<WC.TextBox>().Single(box => box.Text == "10w");
        input.Text = "12.5w";
        Need(view.HasEdits, "A pending threshold must be protected from accidental close.");
        controls.OfType<WC.Button>().Single(button => Equals(button.Content, "保存并应用"))
            .RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        Need(closed && !view.HasEdits && saved?["First"] == 125_000 && saved["Second"] == 100_000,
            "Save must include an exact pending edit and leave other units in the original group.");
    }

    private static IEnumerable<W.DependencyObject> Descendants(W.DependencyObject root)
        => W.LogicalTreeHelper.GetChildren(root).OfType<W.DependencyObject>()
            .SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static void Need(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
