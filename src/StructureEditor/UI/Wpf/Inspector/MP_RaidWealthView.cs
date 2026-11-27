using W = System.Windows;
using WA = System.Windows.Automation;
using WC = System.Windows.Controls;
using WI = System.Windows.Input;
using Store = StructureEditor.Compatibility.MP_RaidWealthStore;

namespace StructureEditor;

internal sealed partial class MP_RaidWealthView : WC.UserControl
{
    private Dictionary<string, long> baseline;
    private readonly Dictionary<string, long> draft;
    private Func<Dictionary<string, long>> load;
    private Action<IReadOnlyDictionary<string, long>, IReadOnlyDictionary<string, long>> persist;
    private readonly Func<bool> confirmDiscard;
    private Dictionary<string, CatalogItem> assets = new(StringComparer.Ordinal);
    private Catalog catalog;
    private readonly MP_WpfTextureCache textures = new();
    private readonly Dictionary<WC.Image, CatalogItem> pendingImages = new();
    private readonly List<WC.Image> paletteImages = new();
    private readonly Stack<(string Id, long Previous)> undo = new();
    private string selected;
    private long band;
    private int filter;

    internal bool HasEdits => PendingInput || !Store.Same(baseline, draft);
    private bool PendingInput => selected != null && exact.Text != Store.Format(Threshold(selected));
    private long Threshold(string id) => id == null ? 0 : draft.GetValueOrDefault(id);
    private string UnitName(string id) => assets.GetValueOrDefault(id)?.Label ?? id;

    internal MP_RaidWealthView(Catalog catalog, Func<Dictionary<string, long>> load,
        Action<IReadOnlyDictionary<string, long>, IReadOnlyDictionary<string, long>> persist,
        string configPath, Func<bool> confirmDiscard)
    {
        this.load = load;
        this.persist = persist;
        this.confirmDiscard = confirmDiscard;
        baseline = load();
        draft = new(baseline, StringComparer.Ordinal);
        BuildLayout(configPath);
        UseCatalog(catalog);
        ChooseInitialBand();
        Refresh();
    }

    internal void FocusSearch() => search.Focus();

    internal void FocusSelection()
    {
        if (!FocusUnit(selected, false)) search.Focus();
    }

    private bool FocusUnit(string id, bool inGallery)
    {
        var panel = inGallery ? (WC.Panel)cards : palette;
        WC.Button button = panel.Children.OfType<WC.Button>().FirstOrDefault(row => Equals(row.Tag, id));
        if (button == null) return false;
        button.Focus();
        button.BringIntoView();
        return true;
    }

    internal bool HandleKey(Keys key)
    {
        var input = WI.Keyboard.FocusedElement as WC.TextBox;
        bool typing = input != null && IsAncestorOf(input);
        switch (key)
        {
            case Keys.Control | Keys.S: Save(); return true;
            case Keys.Control | Keys.F: FocusSearch(); return true;
            case Keys.Control | Keys.Z:
                if (typing && input.CanUndo) return false;
                Undo();
                if (!typing) FocusSelection();
                return true;
            case Keys.Escape when typing: FocusSelection(); return true;
            case Keys.F6 when !typing: axis.FocusBar(band); return true;
        }
        if (typing) return false;
        bool fromGallery = cards.IsKeyboardFocusWithin;
        if (key is Keys.A or Keys.Left or Keys.D or Keys.Right || axis.OwnsFocus && key is Keys.W or Keys.S or Keys.Up or Keys.Down)
        {
            int direction = key is Keys.A or Keys.Left or Keys.W or Keys.Up ? -1 : 1;
            if (fromGallery && StepUnit(direction, true)) return true;
            long[] amounts = draft.Values.Distinct().Order().ToArray();
            int next = StepIndex(Array.IndexOf(amounts, band), direction, amounts.Length);
            if (next >= 0) OpenBand(amounts[next]);
            return true;
        }
        if (key is Keys.W or Keys.Up or Keys.S or Keys.Down)
        {
            int direction = key is Keys.W or Keys.Up ? -1 : 1;
            int step = fromGallery ? Math.Max(1, cards.Columns) * direction : direction;
            if (!StepUnit(step, fromGallery) && fromGallery) FocusSelection();
            return true;
        }
        return false;
    }

    private bool StepUnit(int step, bool inGallery)
    {
        var panel = inGallery ? (WC.Panel)cards : palette;
        string[] units = panel.Children.OfType<WC.Button>().Select(button => (string)button.Tag).ToArray();
        int current = Array.IndexOf(units, selected);
        int next = StepIndex(current, step, units.Length);
        if (next < 0 || (inGallery && next == current)) return false;
        Select(units[next], inGallery);
        FocusUnit(selected, inGallery);
        return true;
    }

    internal static int StepIndex(int current, int step, int count)
        => count == 0 ? -1 : current < 0 ? step >= 0 ? 0 : count - 1 : Math.Clamp(current + step, 0, count - 1);

    internal void RefreshConfiguration(Func<Dictionary<string, long>> read,
        Action<IReadOnlyDictionary<string, long>, IReadOnlyDictionary<string, long>> save)
    {
        if (HasEdits) return;
        Dictionary<string, long> current = read();
        load = read;
        persist = save;
        if (!Store.Same(baseline, current)) ResetTo(current);
        feedback.Text = "";
    }

    internal void SetCatalog(Catalog source)
    {
        bool editing = PendingInput;
        string input = exact.Text;
        UseCatalog(source);
        if (selected == null) ChooseInitialBand();
        Refresh(editing ? input : null);
    }

    private void UseCatalog(Catalog source)
    {
        catalog = source;
        textures.SetCatalog(source);
        assets = (source?.Items ?? []).Where(item => item.Kind == "Pawn" && item.IsMod &&
                (item.Group?.EndsWith("机械体", StringComparison.Ordinal) == true || baseline.ContainsKey(item.DefName)))
            .DistinctBy(item => item.DefName).ToDictionary(item => item.DefName, StringComparer.Ordinal);
    }

    private void ChooseInitialBand()
    {
        long amount = draft.ContainsValue(10 * Store.Wan) ? 10 * Store.Wan : draft.Values
            .GroupBy(value => value).OrderByDescending(group => group.Count()).ThenBy(group => group.Key)
            .Select(group => group.Key).FirstOrDefault();
        band = amount;
        selected = UnitIds().FirstOrDefault(id => Threshold(id) == amount);
    }

    private IEnumerable<string> UnitIds() => assets.Keys.Union(draft.Keys, StringComparer.Ordinal)
        .OrderBy(UnitName, StringComparer.CurrentCultureIgnoreCase).ThenBy(id => id, StringComparer.Ordinal);

    private void OpenBand(long amount)
    {
        if (!CommitInput()) return;
        band = amount;
        if (Threshold(selected) != amount) selected = UnitIds().FirstOrDefault(id => Threshold(id) == amount);
        Refresh();
        axis.FocusBar(band);
    }

    private void Select(string id, bool fromGallery)
    {
        if (!CommitInput() || id == selected && band == Threshold(id)) return;
        selected = id;
        band = Threshold(id);
        Refresh();
        FocusUnit(id, fromGallery);
    }

    private bool CommitInput()
    {
        if (!PendingInput) return true;
        if (!Store.TryParseAmount(exact.Text, out long amount))
        {
            ShowError("请输入有效的财富门槛，例如 10w 或 12.5w。");
            exact.Focus();
            return false;
        }
        ChangeAmount(selected, amount);
        return true;
    }

    private void ChangeAmount(string id, long amount)
    {
        if (id == null || (id != selected && !CommitInput())) return;
        long previous = Threshold(id);
        if (previous != amount) undo.Push((id, previous));
        SetAmount(id, amount);
    }

    private void SetAmount(string id, long amount)
    {
        if (amount == 0) draft.Remove(id);
        else draft[id] = amount;
        selected = assets.ContainsKey(id) || draft.ContainsKey(id) ? id : null;
        band = selected == null ? 0 : amount;
        feedback.Text = "";
        Refresh();
    }

    private void Undo()
    {
        if (PendingInput)
        {
            exact.Text = Store.Format(Threshold(selected));
            feedback.Text = "";
            return;
        }
        if (undo.TryPop(out var edit)) SetAmount(edit.Id, edit.Previous);
    }

    internal bool Save()
    {
        if (!CommitInput()) return false;
        if (!HasEdits) return true;
        try
        {
            persist(draft, baseline);
            baseline = new(draft, StringComparer.Ordinal);
            undo.Clear();
            UpdateDraftControls();
            feedback.Text = "已保存并应用";
            return true;
        }
        catch (Exception error)
        {
            ShowError(error.Message);
            return false;
        }
    }

    private void Discard()
    {
        if (!confirmDiscard()) return;
        try { ResetTo(load()); }
        catch (Exception error) { ShowError(error.Message); }
    }

    private void ResetTo(Dictionary<string, long> current)
    {
        baseline = current;
        draft.Clear();
        foreach (var (id, amount) in baseline) draft.Add(id, amount);
        undo.Clear();
        UseCatalog(catalog);
        if (selected == null || (!assets.ContainsKey(selected) && !draft.ContainsKey(selected))) ChooseInitialBand();
        else band = Threshold(selected);
        feedback.Text = "";
        Refresh();
    }

    internal void ShowError(string error) => feedback.Text = error;

    private void Refresh(string pendingInput = null)
    {
        pendingImages.Clear();
        long amount = Threshold(selected);
        axis.ShowAmounts(draft.Values, band);
        total.Text = $"{draft.Count} 台已设门槛";
        groupCount.Text = $"{draft.Values.Distinct().Count()} 个档位";
        RefreshPalette();
        cards.Children.Clear();
        string[] shown = UnitIds().Where(id => band > 0 ? Threshold(id) == band : id == selected).ToArray();
        bandTitle.Text = band == 0 ? "未设门槛" : $"{Store.Format(band)} 档 · {shown.Length} 台";
        foreach (string id in shown) cards.Children.Add(UnitRow(id, true));
        emptyGallery.Text = shown.Length == 0 ? "从机械体库选择单位并设置门槛。" : "";
        emptyGallery.Visibility = shown.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        UpdateInspector(amount, pendingInput);
        UpdateDraftControls();
    }

    private void RefreshPalette()
    {
        foreach (WC.Image image in paletteImages) pendingImages.Remove(image);
        paletteImages.Clear();
        palette.Children.Clear();
        string query = search.Text.Trim();
        foreach (string id in UnitIds())
        {
            bool configured = Threshold(id) > 0;
            if ((filter == 1 && !configured) || (filter == 2 && configured)) continue;
            string pack = assets.GetValueOrDefault(id)?.Pack ?? "";
            if (query.Length == 0 || id.Contains(query, StringComparison.OrdinalIgnoreCase)
                || UnitName(id).Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || pack.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                palette.Children.Add(UnitRow(id, false));
        }
        int count = palette.Children.Count;
        libraryCount.Text = $"{count} 台";
        if (count == 0) palette.Children.Add(Copy(assets.Count == 0 && draft.Count == 0
            ? "还没有可编辑的模组机械体。素材加载后会自动更新。" : "未找到机械体", 12, true));
        for (int i = 0; i < filters.Length; i++) PaintChoice(filters[i], filter == i);
    }

    private WC.Button UnitRow(string id, bool card)
    {
        var asset = assets.GetValueOrDefault(id);
        var button = Action("", () => Select(id, card));
        button.Margin = card ? new W.Thickness(0, 0, 8, 8) : new W.Thickness(0, 0, 0, 2);
        button.Height = card ? GalleryTileHeight : 46;
        button.HorizontalContentAlignment = W.HorizontalAlignment.Stretch;
        button.Tag = id;
        button.ToolTip = asset == null ? id + " · 素材未加载" : $"{id}\n{asset.Pack}";
        string wealth = Threshold(id) > 0 ? Store.Format(Threshold(id)) : "未设";
        WA.AutomationProperties.SetName(button, UnitName(id) + " " + wealth);
        PaintChoice(button, id == selected);
        W.Media.Brush ink = button.Foreground;
        var row = new WC.DockPanel { LastChildFill = true };
        double spriteSize = card ? 40 : 28;
        var image = new WC.Image { Width = spriteSize, Height = spriteSize, Margin = new W.Thickness(0, 0, 7, 0) };
        QueueImage(image, asset);
        if (!card && pendingImages.ContainsKey(image)) paletteImages.Add(image);
        Dock(row, image, WC.Dock.Left);
        var name = new WC.TextBlock { Text = UnitName(id), FontSize = card ? 15 : 13, Foreground = ink,
            TextTrimming = W.TextTrimming.CharacterEllipsis, VerticalAlignment = W.VerticalAlignment.Center };
        var value = new WC.TextBlock { Text = wealth, Foreground = ink, Opacity = .75,
            FontSize = card ? 13 : 12, VerticalAlignment = W.VerticalAlignment.Center };
        if (card)
        {
            var stack = new WC.StackPanel { VerticalAlignment = W.VerticalAlignment.Center };
            stack.Children.Add(name);
            stack.Children.Add(value);
            row.Children.Add(stack);
        }
        else
        {
            value.Margin = new W.Thickness(5, 0, 0, 0);
            Dock(row, value, WC.Dock.Right);
            row.Children.Add(name);
        }
        button.Content = row;
        W.Point? start = null;
        button.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(button);
        button.PreviewMouseLeftButtonUp += (_, _) => start = null;
        button.PreviewMouseMove += (_, e) =>
        {
            if (start is not W.Point origin || e.LeftButton != WI.MouseButtonState.Pressed) return;
            W.Vector delta = e.GetPosition(button) - origin;
            if (Math.Abs(delta.X) < W.SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < W.SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            W.DragDrop.DoDragDrop(button, new W.DataObject(MP_RaidWealthAxis.DragFormat, id), W.DragDropEffects.Copy);
        };
        return button;
    }

    private void QueueImage(WC.Image image, CatalogItem asset)
    {
        image.Source = textures.TryGet(asset);
        if (asset != null && image.Source == null) pendingImages[image] = asset;
    }

    internal void RefreshImages()
    {
        foreach (var (image, asset) in pendingImages.ToArray())
        {
            image.Source = textures.TryGet(asset);
            if (image.Source != null) pendingImages.Remove(image);
        }
        UpdatePortraitPlaceholder();
    }
}
