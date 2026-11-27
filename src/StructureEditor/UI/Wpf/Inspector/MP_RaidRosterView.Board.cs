using System.ComponentModel;
using System.Globalization;
using StructureEditor.Compatibility;
using W = System.Windows;
using WA = System.Windows.Automation;
using WC = System.Windows.Controls;
using WD = System.Windows.Data;
using WM = System.Windows.Media;
using UI = StructureEditor.MP_RaidWealthView;

namespace StructureEditor;

internal sealed partial class MP_RaidRosterView
{
    private const int CardWidth = 112, CardGap = 8;
    private static readonly string[] BoardStates = ["已授权", "游戏判定", "未授权"];
    private readonly MP_WpfTextureCache portraits = new();
    private readonly List<UnitRow> boardRows = new();
    private readonly WC.StackPanel boardSummary = new();
    private readonly WC.Grid distribution = new() { Height = 5, Margin = new W.Thickness(0, 0, 0, 8) };
    private readonly WC.Button[] boardFilters = new WC.Button[4];
    private readonly WC.TextBlock boardEmpty = UI.Copy("", 14, true);
    private WC.Image inspectorPortrait;
    private CatalogItem inspectorAsset;
    private int boardFilter = -1;

    private sealed class UnitRow(string id, string label, string package, CatalogItem asset, int state, string manual) : INotifyPropertyChanged
    {
        public string Id { get; } = id;
        public string Label { get; } = label;
        public string Package { get; } = package;
        public int State { get; } = state;
        public string Lane => BoardStates[State];
        public string Tag => Asset == null ? "素材未加载" : manual == null ? "" : "手动";
        public string Placeholder => Portrait == null ? "—" : "";
        public string WeightText { get; private set; } = "";
        public double WeightWidth { get; private set; }
        public W.Visibility WeightVisible => State == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        public WM.ImageSource Portrait { get; private set; }
        public CatalogItem Asset { get; } = asset;
        public string Description => $"{Label} · {Lane}" + (State == 0 ? " · " + WeightText : "") +
            $"\n{Id}" + (Package == null ? "" : "\n" + Package);

        public event PropertyChangedEventHandler PropertyChanged;

        internal void UpdateWeight(string value, double width)
        {
            if (WeightText == value && WeightWidth == width) return;
            WeightText = value;
            WeightWidth = width;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WeightText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WeightWidth)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Description)));
        }

        internal void UpdatePortrait(WM.ImageSource image)
        {
            if (image == null || ReferenceEquals(Portrait, image)) return;
            Portrait = image;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Portrait)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Placeholder)));
        }
    }

    private static int BoardState(bool? membership) => membership switch { true => 0, null => 1, _ => 2 };

    private W.FrameworkElement BuildBoardSummary()
    {
        boardSummary.Margin = new W.Thickness(0, 0, 0, 8);
        var filters = new WC.WrapPanel();
        for (int index = 0; index < BoardStates.Length; index++)
        {
            distribution.ColumnDefinitions.Add(new WC.ColumnDefinition());
            var segment = new WC.Border
            {
                Margin = new W.Thickness(0, 0, index == BoardStates.Length - 1 ? 0 : 2, 0),
                Background = MP_StudioTheme.Brush(index switch { 0 => (byte)235, 1 => (byte)125, _ => (byte)42 }, MP_StudioTheme.Accent)
            };
            WC.Grid.SetColumn(segment, index);
            distribution.Children.Add(segment);
        }
        boardSummary.Children.Add(distribution);
        for (int index = 0; index < boardFilters.Length; index++)
        {
            int filter = index - 1;
            var button = UI.Action("", () =>
            {
                var next = boardFilter == filter ? -1 : filter;
                if (next == boardFilter) return;
                boardFilter = next;
                RefreshUnits();
                if (units.SelectedItem != null) units.ScrollIntoView(units.SelectedItem);
            });
            button.Margin = new W.Thickness(0, 0, 6, 3);
            button.MinHeight = 27;
            boardFilters[index] = button;
            filters.Children.Add(button);
        }
        boardSummary.Children.Add(filters);
        return boardSummary;
    }

    private void UpdateBoardSummary(int[] counts, bool editing)
    {
        RefreshQueueSummary();
        RefreshQueueLabels();
        if (!editing) return;
        int total = counts.Sum();
        distribution.Visibility = total > 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        for (int index = 0; index < counts.Length; index++)
            distribution.ColumnDefinitions[index].Width = new W.GridLength(counts[index], W.GridUnitType.Star);
        for (int index = 0; index < boardFilters.Length; index++)
        {
            string label = index == 0 ? "全部" : BoardStates[index - 1];
            int number = index == 0 ? total : counts[index - 1];
            var button = boardFilters[index];
            button.Content = $"{label} {number}";
            button.Visibility = index == 0 || number > 0 || boardFilter == index - 1 ? W.Visibility.Visible : W.Visibility.Collapsed;
            WA.AutomationProperties.SetName(button, $"{label} {number} 台");
            UI.PaintChoice(button, boardFilter == index - 1);
        }
    }

    private void RefreshQueueSummary()
    {
        if (group == null || section is MP_RosterSection.Cocoon or MP_RosterSection.Compatibility)
        {
            count.Text = "";
            return;
        }
        string Option(string field, string fallback) => draft.Get(group.SettingsScope, group.Id, field, Default(field, fallback));
        count.Text = section == MP_RosterSection.Main ? $"类别权重 {Option("weight", "1")}"
            : $"{Option("min", "1")}–{Option("max", "3")} 台 · {Option("cpMin", "120")}–{Option("cpMax", "420")} CP";
    }

    private void RefreshBoardWeights()
    {
        RefreshQueueSummary();
        if (group == null) return;
        string Weight(string id) => draft.Get(group.Scope, id, "weight", defaults.MemberDefault(group, id, "weight")) ?? "1";
        double max = UnitIds().Where(id => Membership(id) == true).Select(id => ParseWeight(Weight(id))).DefaultIfEmpty().Max();
        foreach (UnitRow row in boardRows)
        {
            string value = Weight(row.Id);
            string caption = row.State != 0 ? row.Lane : value.Length > 12 ? "权重无效" : $"权重 {value}";
            double width = row.State == 0 && max > 0 ? ParseWeight(value) / max * 74 : 0;
            row.UpdateWeight(caption, width);
        }
    }

    private static double ParseWeight(string value)
        => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            && double.IsFinite(number) && number > 0 ? number : 0;

    private void UpdateSelectionActions()
    {
        UnitRow[] picked = units.SelectedItems.OfType<UnitRow>().ToArray();
        addUnits.IsEnabled = picked.Any(row => row.State != 0);
        removeUnits.IsEnabled = picked.Any(row => row.State != 2);
        string suffix = picked.Length > 1 ? $" {picked.Length}" : "";
        addUnits.Content = "加入所选" + suffix;
        removeUnits.Content = "移出所选" + suffix;
    }

    private W.FrameworkElement QueueLabel(MP_RosterGroup item)
    {
        var label = new WC.DockPanel();
        if (item.Section != MP_RosterSection.Compatibility)
        {
            int members = item.Entries.Keys.Concat(draft.Entries.Keys.Where(key => key.Scope == item.Scope).Select(key => key.Unit)).Distinct()
                .Count(id => MemberState(item, id) == true);
            var badge = new WC.TextBlock { Text = members.ToString(CultureInfo.InvariantCulture), FontSize = 12,
                Opacity = .72, Margin = new W.Thickness(7, 0, 1, 0), VerticalAlignment = W.VerticalAlignment.Center };
            WC.DockPanel.SetDock(badge, WC.Dock.Right);
            label.Children.Add(badge);
        }
        label.Children.Add(new WC.TextBlock { Text = Label(item), TextTrimming = W.TextTrimming.CharacterEllipsis,
            VerticalAlignment = W.VerticalAlignment.Center });
        return label;
    }

    private void RefreshQueueLabels()
    {
        foreach (WC.ListBoxItem row in queues.Items)
            if (row.Tag is MP_RosterGroup item)
            {
                row.Content = QueueLabel(item);
                row.ToolTip = Label(item);
            }
    }

    private W.FrameworkElement InspectUnit(UnitRow unit)
    {
        var hero = new WC.DockPanel { Margin = new W.Thickness(0, 7, 0, 9) };
        inspectorAsset = unit.Asset;
        inspectorPortrait = new WC.Image { Width = 49, Height = 49, Stretch = WM.Stretch.Uniform,
            Source = portraits.TryGet(inspectorAsset) };
        WM.RenderOptions.SetBitmapScalingMode(inspectorPortrait, WM.BitmapScalingMode.NearestNeighbor);
        var frame = new WC.Border { Padding = new W.Thickness(4), Margin = new W.Thickness(0, 0, 8, 0),
            Background = MP_StudioTheme.Brush(MP_StudioTheme.Canvas), Child = inspectorPortrait };
        WC.DockPanel.SetDock(frame, WC.Dock.Left);
        hero.Children.Add(frame);
        var info = new WC.StackPanel { VerticalAlignment = W.VerticalAlignment.Center };
        var name = UI.Copy(unit.Label, 16);
        name.TextWrapping = W.TextWrapping.Wrap;
        info.Children.Add(name);
        var def = UI.Copy(unit.Id, 12, true);
        def.TextTrimming = W.TextTrimming.CharacterEllipsis;
        def.ToolTip = unit.Id;
        info.Children.Add(def);
        info.Children.Add(UI.Copy(unit.Lane, 12, true));
        hero.Children.Add(info);
        return hero;
    }

    internal void RefreshImages()
    {
        foreach (UnitRow row in boardRows)
            if (row.Portrait == null) row.UpdatePortrait(portraits.TryGet(row.Asset));
        if (inspectorPortrait is { Source: null }) inspectorPortrait.Source = portraits.TryGet(inspectorAsset);
    }

    private void ConfigureBoard()
    {
        units.SelectionMode = WC.SelectionMode.Extended;
        units.FontFamily = MP_LiltTheme.WpfFont;
        units.Background = MP_StudioTheme.Brush(MP_StudioTheme.Window);
        units.ItemTemplate = CardTemplate();
        units.ItemContainerStyle = SelectionStyle(true);
        queues.ItemContainerStyle = SelectionStyle(false);
        units.ItemsPanel = new WC.ItemsPanelTemplate(new W.FrameworkElementFactory(typeof(WC.WrapPanel)));
        units.GroupStyle.Add(new WC.GroupStyle
        {
            HeaderTemplate = LaneTemplate(),
            Panel = new WC.ItemsPanelTemplate(new W.FrameworkElementFactory(typeof(WC.StackPanel)))
        });
        WC.ScrollViewer.SetCanContentScroll(units, false);
        WC.ScrollViewer.SetCanContentScroll(queues, false);
        boardEmpty.Margin = new W.Thickness(12);
        boardEmpty.VerticalAlignment = W.VerticalAlignment.Top;
        boardEmpty.IsHitTestVisible = false;
    }


    private static WC.Grid WithScrollRail(WC.ListBox list)
    {
        var host = new WC.Grid { ClipToBounds = true };
        list.Margin = new W.Thickness(0, 0, 12, 0);
        host.Children.Add(list);
        MP_WpfScrollRail rail = null;
        list.Loaded += (_, _) =>
        {
            if (rail != null || FindScrollViewer(list) is not { } scroller) return;
            rail = new MP_WpfScrollRail(scroller, null);
            host.Children.Add(rail);
        };
        return host;
    }

    private static WC.ScrollViewer FindScrollViewer(W.DependencyObject element)
    {
        for (int i = 0; i < WM.VisualTreeHelper.GetChildrenCount(element); i++)
        {
            W.DependencyObject child = WM.VisualTreeHelper.GetChild(element, i);
            if (child is WC.ScrollViewer viewer) return viewer;
            if (FindScrollViewer(child) is { } nested) return nested;
        }
        return null;
    }

    private static W.DataTemplate LaneTemplate()
    {
        var header = new W.FrameworkElementFactory(typeof(WC.StackPanel));
        header.SetValue(WC.StackPanel.OrientationProperty, WC.Orientation.Horizontal);
        header.SetValue(MarginProperty, new W.Thickness(0, 6, 0, 8));
        var title = TextBinding("Name", 16);
        title.SetValue(WC.TextBlock.ForegroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.Text));
        header.AppendChild(title);
        var number = TextBinding("ItemCount", 12);
        number.SetValue(WC.TextBlock.ForegroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.Secondary));
        number.SetValue(MarginProperty, new W.Thickness(8, 0, 0, 0));
        header.AppendChild(number);
        return new W.DataTemplate { VisualTree = header };
    }

    private static W.DataTemplate CardTemplate()
    {
        var body = new W.FrameworkElementFactory(typeof(WC.StackPanel));
        body.SetValue(MarginProperty, new W.Thickness(7, 5, 7, 4));
        var well = new W.FrameworkElementFactory(typeof(WC.Grid));
        well.SetValue(HeightProperty, 54d);
        var empty = TextBinding(nameof(UnitRow.Placeholder), 17);
        empty.SetValue(HorizontalAlignmentProperty, W.HorizontalAlignment.Center);
        empty.SetValue(OpacityProperty, .6d);
        well.AppendChild(empty);
        var photo = new W.FrameworkElementFactory(typeof(WC.Image));
        photo.SetBinding(WC.Image.SourceProperty, new WD.Binding(nameof(UnitRow.Portrait)));
        photo.SetValue(WC.Image.StretchProperty, WM.Stretch.Uniform);
        photo.SetValue(WidthProperty, 54d);
        photo.SetValue(HeightProperty, 51d);
        photo.SetValue(WM.RenderOptions.BitmapScalingModeProperty, WM.BitmapScalingMode.NearestNeighbor);
        well.AppendChild(photo);
        var tag = TextBinding(nameof(UnitRow.Tag), 10);
        tag.SetValue(HorizontalAlignmentProperty, W.HorizontalAlignment.Right);
        tag.SetValue(VerticalAlignmentProperty, W.VerticalAlignment.Top);
        tag.SetValue(OpacityProperty, .7d);
        well.AppendChild(tag);
        body.AppendChild(well);
        var name = TextBinding(nameof(UnitRow.Label), 13);
        name.SetValue(WC.TextBlock.TextAlignmentProperty, W.TextAlignment.Center);
        name.SetValue(WC.TextBlock.TextTrimmingProperty, W.TextTrimming.CharacterEllipsis);
        body.AppendChild(name);
        var weight = TextBinding(nameof(UnitRow.WeightText), 11);
        weight.SetValue(WC.TextBlock.TextAlignmentProperty, W.TextAlignment.Center);
        weight.SetValue(OpacityProperty, .78d);
        body.AppendChild(weight);
        var track = new W.FrameworkElementFactory(typeof(WC.Grid));
        track.SetValue(WidthProperty, 74d);
        track.SetValue(HeightProperty, 3d);
        track.SetValue(MarginProperty, new W.Thickness(0, 3, 0, 0));
        track.SetValue(WC.Panel.BackgroundProperty, MP_StudioTheme.Brush(90, MP_StudioTheme.Divider));
        track.SetBinding(VisibilityProperty, new WD.Binding(nameof(UnitRow.WeightVisible)));
        var fill = new W.FrameworkElementFactory(typeof(WC.Border));
        fill.SetBinding(WidthProperty, new WD.Binding(nameof(UnitRow.WeightWidth)));
        fill.SetBinding(WC.Border.BackgroundProperty, new WD.Binding("Foreground")
        { RelativeSource = new WD.RelativeSource(WD.RelativeSourceMode.FindAncestor, typeof(WC.ListBoxItem), 1) });
        fill.SetValue(HorizontalAlignmentProperty, W.HorizontalAlignment.Left);
        track.AppendChild(fill);
        body.AppendChild(track);
        return new W.DataTemplate { VisualTree = body };
    }

    private static W.FrameworkElementFactory TextBinding(string path, double size)
    {
        var text = new W.FrameworkElementFactory(typeof(WC.TextBlock));
        text.SetBinding(WC.TextBlock.TextProperty, new WD.Binding(path));
        text.SetValue(WC.TextBlock.FontSizeProperty, size);
        text.SetValue(WC.TextBlock.FontFamilyProperty, MP_LiltTheme.WpfFont);
        text.SetValue(VerticalAlignmentProperty, W.VerticalAlignment.Center);
        return text;
    }

    private static W.Style SelectionStyle(bool cards)
    {
        var style = new W.Style(typeof(WC.ListBoxItem));
        style.Setters.Add(new W.Setter(WC.Control.BackgroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised)));
        style.Setters.Add(new W.Setter(WC.Control.ForegroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.Text)));
        style.Setters.Add(new W.Setter(WC.Control.BorderBrushProperty, MP_StudioTheme.Brush(MP_StudioTheme.Divider)));
        style.Setters.Add(new W.Setter(WC.Control.BorderThicknessProperty, new W.Thickness(cards ? 1 : 0)));
        style.Setters.Add(new W.Setter(WC.Control.PaddingProperty, cards ? new W.Thickness(0) : new W.Thickness(7, 5, 7, 5)));
        style.Setters.Add(new W.Setter(MinHeightProperty, cards ? 105d : 33d));
        style.Setters.Add(new W.Setter(WC.Control.HorizontalContentAlignmentProperty, W.HorizontalAlignment.Stretch));
        if (cards)
        {
            style.Setters.Add(new W.Setter(WidthProperty, (double)CardWidth));
            style.Setters.Add(new W.Setter(MarginProperty, new W.Thickness(0, 0, CardGap, CardGap)));
            style.Setters.Add(new W.Setter(ToolTipProperty, new WD.Binding(nameof(UnitRow.Description))));
            style.Setters.Add(new W.Setter(WA.AutomationProperties.NameProperty, new WD.Binding(nameof(UnitRow.Description))));
        }
        var frame = new W.FrameworkElementFactory(typeof(WC.Border), "Tile");
        frame.SetValue(WC.Border.BackgroundProperty, new W.TemplateBindingExtension(WC.Control.BackgroundProperty));
        frame.SetValue(WC.Border.BorderBrushProperty, new W.TemplateBindingExtension(WC.Control.BorderBrushProperty));
        frame.SetValue(WC.Border.BorderThicknessProperty, new W.TemplateBindingExtension(WC.Control.BorderThicknessProperty));
        frame.SetValue(WC.Border.PaddingProperty, new W.TemplateBindingExtension(WC.Control.PaddingProperty));
        var content = new W.FrameworkElementFactory(typeof(WC.ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, W.HorizontalAlignment.Stretch);
        content.SetValue(VerticalAlignmentProperty, W.VerticalAlignment.Center);
        frame.AppendChild(content);
        var template = new WC.ControlTemplate(typeof(WC.ListBoxItem)) { VisualTree = frame };
        var hover = new W.Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new W.Setter(WC.Border.BackgroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.Hover), "Tile"));
        template.Triggers.Add(hover);
        var selected = new W.Trigger { Property = WC.ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new W.Setter(WC.Border.BackgroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.Active), "Tile"));
        selected.Setters.Add(new W.Setter(WC.Control.ForegroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.ActiveText)));
        template.Triggers.Add(selected);
        var focus = new W.Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new W.Setter(WC.Border.BorderThicknessProperty, new W.Thickness(1), "Tile"));
        focus.Setters.Add(new W.Setter(WC.Border.BorderBrushProperty, MP_StudioTheme.Brush(MP_StudioTheme.Accent), "Tile"));
        template.Triggers.Add(focus);
        style.Setters.Add(new W.Setter(WC.Control.TemplateProperty, template));
        return style;
    }
}
