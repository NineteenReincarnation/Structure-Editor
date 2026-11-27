using W = System.Windows;
using WA = System.Windows.Automation;
using WC = System.Windows.Controls;
using WI = System.Windows.Input;
using WM = System.Windows.Media;
using Store = StructureEditor.Compatibility.MP_RaidWealthStore;

namespace StructureEditor;

internal sealed class MP_RaidWealthView : WC.UserControl
{
    private readonly Dictionary<string, long> baseline, draft;
    private readonly Dictionary<string, CatalogItem> assets;
    private readonly MP_WpfTextureCache textures = new();
    private readonly Stack<(string Id, long Previous)> undo = new();
    private readonly WC.StackPanel palette = new(), members = new();
    private readonly WC.TextBox search = Input("搜索机械体或模组"), exact = Input("财富门槛（w）");
    private readonly WC.TextBlock bandTitle = Text("", 16), selectedTitle = Text("", 14), status = Text("", 13, true);
    private readonly MP_RaidWealthAxis axis = new();
    private readonly WC.Button undoButton, clearButton, applyButton;
    private string selected;
    private long first, last;
    private bool saved;

    internal bool HasEdits => !saved && (PendingInput || !Store.Same(baseline, draft));
    private bool PendingInput => selected != null && exact.Text != Store.Format(Threshold(selected));

    internal MP_RaidWealthView(Catalog catalog, Dictionary<string, long> baseline,
        Action<IReadOnlyDictionary<string, long>> saveThresholds, string configPath, Action close)
    {
        this.baseline = baseline;
        draft = new(baseline, StringComparer.Ordinal);
        assets = (catalog?.Items ?? []).Where(item => item.Kind == "Pawn" && item.IsMod
            && (item.Group?.EndsWith("机械体", StringComparison.Ordinal) == true || baseline.ContainsKey(item.DefName)))
            .DistinctBy(item => item.DefName).ToDictionary(item => item.DefName, StringComparer.Ordinal);
        textures.SetCatalog(catalog);
        FontFamily = MP_LiltTheme.WpfFont;
        Background = MP_StudioTheme.Brush(MP_StudioTheme.Window);
        Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Text);
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        WM.TextOptions.SetTextFormattingMode(this, WM.TextFormattingMode.Display);
        WM.TextOptions.SetTextRenderingMode(this, WM.TextRenderingMode.Aliased);

        var root = new WC.Grid { Margin = new W.Thickness(14) };
        root.RowDefinitions.Add(new WC.RowDefinition { Height = W.GridLength.Auto });
        root.RowDefinitions.Add(new WC.RowDefinition());
        root.RowDefinitions.Add(new WC.RowDefinition { Height = W.GridLength.Auto });
        Put(root, Text("袭击财富线", 20), 0);

        var body = new WC.Grid { Margin = new W.Thickness(0, 10, 0, 10) };
        body.ColumnDefinitions.Add(new WC.ColumnDefinition { Width = new W.GridLength(235) });
        body.ColumnDefinitions.Add(new WC.ColumnDefinition());
        Put(root, body, 1);
        var left = new WC.DockPanel { Margin = new W.Thickness(0, 0, 12, 0), Background = MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised) };
        Dock(left, Text("模组机械体", 15), WC.Dock.Top);
        search.Margin = new W.Thickness(0, 6, 0, 8);
        search.ToolTip = "搜索机械体名称、DefName 或模组";
        Dock(left, search, WC.Dock.Top);
        left.Children.Add(Scroll(palette));
        Put(body, left, 0);

        var right = new WC.Grid();
        right.RowDefinitions.Add(new WC.RowDefinition { Height = W.GridLength.Auto });
        right.RowDefinitions.Add(new WC.RowDefinition { Height = W.GridLength.Auto });
        right.RowDefinitions.Add(new WC.RowDefinition());
        right.RowDefinitions.Add(new WC.RowDefinition { Height = W.GridLength.Auto });
        Put(body, right, 0, 1);
        axis.ToolTip = "点击档位查看名单。选中机械体后可点击刻度，也可将机械体拖到轴上。";
        Put(right, axis, 0);
        bandTitle.Margin = new W.Thickness(0, 10, 0, 6);
        Put(right, bandTitle, 1);
        Put(right, Scroll(members), 2);

        var fields = new WC.DockPanel { Margin = new W.Thickness(0, 8, 0, 0) };
        Dock(fields, selectedTitle, WC.Dock.Top);
        var inputs = new WC.WrapPanel { Margin = new W.Thickness(0, 5, 0, 0) };
        inputs.Children.Add(Text("财富门槛（w）", 13, true));
        exact.Width = 115;
        exact.Margin = new W.Thickness(7, 0, 0, 0);
        inputs.Children.Add(exact);
        applyButton = Action("定位", () => CommitInput());
        inputs.Children.Add(applyButton);
        clearButton = Action("清除", () => { if (selected != null) ChangeAmount(selected, 0); });
        inputs.Children.Add(clearButton);
        fields.Children.Add(inputs);
        Put(right, fields, 3);

        var footer = new WC.DockPanel { LastChildFill = true };
        var buttons = new WC.StackPanel { Orientation = WC.Orientation.Horizontal };
        undoButton = Action("撤销", Undo);
        buttons.Children.Add(undoButton);
        buttons.Children.Add(Action("取消", close));
        var save = Action("保存并应用", () =>
        {
            if (!CommitInput()) return;
            try
            {
                if (!Store.Same(baseline, draft)) saveThresholds(draft);
                saved = true;
                close();
            }
            catch (Exception exception)
            {
                status.Text = exception.Message;
            }
        });
        save.ToolTip = configPath;
        buttons.Children.Add(save);
        Dock(footer, buttons, WC.Dock.Right);
        status.TextWrapping = W.TextWrapping.Wrap;
        footer.Children.Add(status);
        Put(root, footer, 2);
        Content = root;

        search.TextChanged += (_, _) => RefreshPalette();
        exact.KeyDown += (_, e) =>
        {
            if (e.Key != WI.Key.Enter) return;
            CommitInput();
            e.Handled = true;
        };
        axis.BandSelected += OpenBand;
        axis.AmountSelected += amount => { if (selected != null) ChangeAmount(selected, amount); };
        axis.UnitDropped += ChangeAmount;

        long defaultAmount = draft.ContainsValue(10 * Store.Wan) ? 10 * Store.Wan : draft.Values
            .GroupBy(value => value).OrderByDescending(group => group.Count()).ThenBy(group => group.Key)
            .Select(group => group.Key).FirstOrDefault();
        selected = UnitIds().FirstOrDefault(id => Threshold(id) == defaultAmount);
        first = last = defaultAmount;
        Refresh();
        if (assets.Count == 0) status.Text = "未读取到模组机械体素材。仍可编辑已有门槛。";
    }

    private long Threshold(string id) => draft.GetValueOrDefault(id);
    private string UnitName(string id) => assets.GetValueOrDefault(id)?.Label ?? id;
    private IEnumerable<string> UnitIds() => assets.Keys.Union(draft.Keys, StringComparer.Ordinal)
        .OrderBy(UnitName, StringComparer.CurrentCultureIgnoreCase).ThenBy(id => id, StringComparer.Ordinal);

    private void OpenBand(long minimum, long maximum)
    {
        if (!CommitInput()) return;
        first = minimum;
        last = maximum;
        if (selected == null || Threshold(selected) < minimum || Threshold(selected) > maximum)
            selected = UnitIds().FirstOrDefault(id => Threshold(id) >= minimum && Threshold(id) <= maximum);
        Refresh();
    }

    private void Select(string id, bool keepBand)
    {
        if (id == selected || !CommitInput()) return;
        selected = id;
        if (!keepBand) first = last = Threshold(id);
        Refresh();
    }

    private bool CommitInput()
    {
        if (!PendingInput) return true;
        if (!Store.TryParseAmount(exact.Text, out long amount))
        {
            status.Text = "请输入有效的财富门槛，例如 10w 或 12.5w。";
            exact.Focus();
            return false;
        }
        ChangeAmount(selected, amount);
        return true;
    }

    private void ChangeAmount(string id, long amount)
    {
        if (id != selected && !CommitInput()) return;
        long previous = Threshold(id);
        if (previous != amount) undo.Push((id, previous));
        SetAmount(id, amount);
    }

    private void SetAmount(string id, long amount)
    {
        if (amount == 0) draft.Remove(id);
        else draft[id] = amount;
        selected = UnitIds().Contains(id) ? id : null;
        first = last = selected == null ? 0 : amount;
        status.Text = "";
        Refresh();
    }

    private void Undo()
    {
        if (undo.TryPop(out var edit)) SetAmount(edit.Id, edit.Previous);
    }

    private void Refresh()
    {
        axis.ShowAmounts(draft.Values, first, last);
        RefreshPalette();
        members.Children.Clear();
        var shown = UnitIds().Where(id => first > 0 ? Threshold(id) >= first && Threshold(id) <= last : id == selected).ToArray();
        bandTitle.Text = first == 0 ? "未设置门槛" : first == last ? $"{Store.Format(first)} 档 · {shown.Length} 台"
            : $"{Store.Format(first)}–{Store.Format(last)} · {shown.Length} 台";
        foreach (var group in shown.GroupBy(Threshold).OrderBy(group => group.Key))
        {
            if (first != last) members.Children.Add(Text($"{Store.Format(group.Key)} · {group.Count()} 台", 13, true));
            foreach (string id in group)
            {
                WC.Button row = UnitRow(id, true);
                members.Children.Add(row);
                if (id == selected) row.Loaded += (_, _) => row.BringIntoView();
            }
        }
        if (shown.Length == 0) members.Children.Add(Text("从左侧选中机械体以设置门槛。", 13, true));
        if (selected == null || !assets.ContainsKey(selected))
            selectedTitle.Text = selected ?? "财富门槛";
        else selectedTitle.Text = $"{UnitName(selected)}  ·  {selected}";
        exact.Text = selected == null ? "" : Store.Format(Threshold(selected));
        exact.IsEnabled = applyButton.IsEnabled = selected != null;
        clearButton.IsEnabled = selected != null && Threshold(selected) > 0;
        undoButton.IsEnabled = undo.Count > 0;
    }

    private void RefreshPalette()
    {
        palette.Children.Clear();
        string query = search.Text.Trim();
        foreach (string id in UnitIds())
        {
            string pack = assets.GetValueOrDefault(id)?.Pack ?? "";
            if (query.Length == 0 || id.Contains(query, StringComparison.OrdinalIgnoreCase)
                || UnitName(id).Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || pack.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                palette.Children.Add(UnitRow(id, false));
        }
        if (palette.Children.Count == 0) palette.Children.Add(Text("未找到机械体", 13, true));
    }

    private WC.Button UnitRow(string id, bool detail)
    {
        var asset = assets.GetValueOrDefault(id);
        var button = Action("", () => Select(id, detail));
        button.Margin = new W.Thickness(0, 0, 0, 2);
        button.MinHeight = detail ? 42 : 34;
        button.HorizontalContentAlignment = W.HorizontalAlignment.Stretch;
        button.ToolTip = asset == null ? id + " · 素材未加载" : id + " · " + asset.Pack;
        WA.AutomationProperties.SetName(button, UnitName(id) + " " + Store.Format(Threshold(id)));
        button.Background = MP_StudioTheme.Brush(id == selected ? MP_StudioTheme.Active : MP_StudioTheme.PanelRaised);
        button.Foreground = MP_StudioTheme.Brush(id == selected ? MP_StudioTheme.ActiveText : MP_StudioTheme.Text);
        var row = new WC.DockPanel();
        if (detail && textures.TryGet(asset) is { } image)
            Dock(row, new WC.Image { Source = image, Width = 32, Height = 32, Margin = new W.Thickness(0, 0, 8, 0) }, WC.Dock.Left);
        if (Threshold(id) > 0)
            Dock(row, new WC.TextBlock { Text = Store.Format(Threshold(id)), Margin = new W.Thickness(7, 0, 0, 0),
                VerticalAlignment = W.VerticalAlignment.Center }, WC.Dock.Right);
        row.Children.Add(new WC.TextBlock { Text = UnitName(id), TextTrimming = W.TextTrimming.CharacterEllipsis,
            VerticalAlignment = W.VerticalAlignment.Center });
        button.Content = row;
        W.Point? start = null;
        button.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(button);
        button.PreviewMouseLeftButtonUp += (_, _) => start = null;
        button.PreviewMouseMove += (_, e) =>
        {
            if (start is not W.Point origin || e.LeftButton != WI.MouseButtonState.Pressed) return;
            W.Vector delta = e.GetPosition(button) - origin;
            if (Math.Abs(delta.X) < W.SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(delta.Y) < W.SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            W.DragDrop.DoDragDrop(button, new W.DataObject(MP_RaidWealthAxis.DragFormat, id), W.DragDropEffects.Copy);
        };
        return button;
    }

    private static WC.TextBox Input(string name)
    {
        var box = new WC.TextBox
        {
            Background = MP_StudioTheme.Brush(MP_StudioTheme.Input), Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Text),
            BorderBrush = MP_StudioTheme.Brush(MP_StudioTheme.Divider), CaretBrush = MP_StudioTheme.Brush(MP_StudioTheme.Accent),
            Padding = new W.Thickness(6, 4, 6, 4), MinHeight = MP_StudioTheme.FieldHeight
        };
        WA.AutomationProperties.SetName(box, name);
        return box;
    }

    private static WC.TextBlock Text(string value, double size, bool muted = false) => new()
    {
        Text = value, FontSize = size, VerticalAlignment = W.VerticalAlignment.Center,
        Foreground = MP_StudioTheme.Brush(muted ? MP_StudioTheme.Secondary : MP_StudioTheme.Text)
    };

    internal static WC.Button Action(string label, Action invoke)
    {
        var button = new WC.Button
        {
            Content = label, Style = ButtonStyle, Padding = new W.Thickness(9, 3, 9, 3),
            MinHeight = MP_StudioTheme.FieldHeight, Margin = new W.Thickness(4, 0, 0, 0)
        };
        button.Click += (_, _) => invoke();
        return button;
    }

    private static readonly W.Style ButtonStyle = MakeButtonStyle();

    private static W.Style MakeButtonStyle()
    {
        var style = new W.Style(typeof(WC.Button));
        style.Setters.Add(new W.Setter(WC.Control.BackgroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised)));
        style.Setters.Add(new W.Setter(WC.Control.BorderBrushProperty, MP_StudioTheme.Brush(MP_StudioTheme.Divider)));
        style.Setters.Add(new W.Setter(WC.Control.ForegroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.Text)));
        var border = new W.FrameworkElementFactory(typeof(WC.Border), "Outline");
        border.SetValue(WC.Border.BorderBrushProperty, new W.TemplateBindingExtension(WC.Control.BorderBrushProperty));
        border.SetValue(WC.Border.BackgroundProperty, new W.TemplateBindingExtension(WC.Control.BackgroundProperty));
        border.SetValue(WC.Border.BorderThicknessProperty, new W.Thickness(1));
        var content = new W.FrameworkElementFactory(typeof(WC.ContentPresenter));
        content.SetValue(W.FrameworkElement.MarginProperty, new W.TemplateBindingExtension(WC.Control.PaddingProperty));
        content.SetValue(W.FrameworkElement.HorizontalAlignmentProperty, new W.TemplateBindingExtension(WC.Control.HorizontalContentAlignmentProperty));
        content.SetValue(W.FrameworkElement.VerticalAlignmentProperty, W.VerticalAlignment.Center);
        border.AppendChild(content);
        var template = new WC.ControlTemplate(typeof(WC.Button)) { VisualTree = border };
        foreach (var state in new[] { W.UIElement.IsMouseOverProperty, W.UIElement.IsKeyboardFocusedProperty })
        {
            var trigger = new W.Trigger { Property = state, Value = true };
            trigger.Setters.Add(new W.Setter(WC.Border.BorderBrushProperty, MP_StudioTheme.Brush(MP_StudioTheme.Accent), "Outline"));
            template.Triggers.Add(trigger);
        }
        var disabled = new W.Trigger { Property = W.UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new W.Setter(W.UIElement.OpacityProperty, .45, "Outline"));
        template.Triggers.Add(disabled);
        style.Setters.Add(new W.Setter(WC.Control.TemplateProperty, template));
        return style;
    }

    private static WC.Grid Scroll(WC.StackPanel panel)
    {
        var grid = new WC.Grid { ClipToBounds = true };
        var scroller = new WC.ScrollViewer { Content = panel, VerticalScrollBarVisibility = WC.ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = WC.ScrollBarVisibility.Disabled, Margin = new W.Thickness(0, 0, 12, 0) };
        grid.Children.Add(scroller);
        grid.Children.Add(new MP_WpfScrollRail(scroller, null));
        return grid;
    }

    private static void Put(WC.Grid parent, W.UIElement child, int row, int column = 0)
    {
        WC.Grid.SetRow(child, row);
        WC.Grid.SetColumn(child, column);
        parent.Children.Add(child);
    }

    private static void Dock(WC.DockPanel parent, W.UIElement child, WC.Dock side)
    {
        WC.DockPanel.SetDock(child, side);
        parent.Children.Add(child);
    }
}
