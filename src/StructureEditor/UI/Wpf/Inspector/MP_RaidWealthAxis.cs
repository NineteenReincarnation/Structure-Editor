using W = System.Windows;
using WC = System.Windows.Controls;
using WS = System.Windows.Shapes;
using Store = StructureEditor.Compatibility.MP_RaidWealthStore;

namespace StructureEditor;

internal sealed class MP_RaidWealthAxis : WC.UserControl
{
    internal const string DragFormat = "StructureEditor.MechProtocol.RaidWealthUnit";
    private static readonly W.Media.Brush BackgroundInk = MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised);
    private readonly WC.Canvas plot = new() { Background = BackgroundInk, ClipToBounds = true };
    private readonly WC.Canvas rail = new() { Background = BackgroundInk, Height = 28, ClipToBounds = true };
    private readonly WC.ScrollViewer scroll;
    private readonly WC.DockPanel scrollControls = new() { Height = 22, Visibility = W.Visibility.Collapsed };
    private readonly Dictionary<long, WC.Button> bars = new();
    private (long Amount, int Count)[] groups = [];
    private long selected;
    private double slotWidth = 54;

    internal event Action<long> BandSelected;
    internal event Action<long> AmountSelected;
    internal event Action<string, long> UnitDropped;
    internal bool OwnsFocus => plot.IsKeyboardFocusWithin;

    internal MP_RaidWealthAxis()
    {
        var root = new WC.DockPanel();
        WC.DockPanel.SetDock(rail, WC.Dock.Bottom);
        root.Children.Add(rail);
        scroll = new WC.ScrollViewer
        {
            Content = plot, HorizontalScrollBarVisibility = WC.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = WC.ScrollBarVisibility.Disabled, Focusable = false
        };
        WC.DockPanel.SetDock(scrollControls, WC.Dock.Bottom);
        var back = ScrollButton("‹", "查看前面的档位", -1);
        var next = ScrollButton("›", "查看后面的档位", 1);
        WC.DockPanel.SetDock(back, WC.Dock.Left);
        WC.DockPanel.SetDock(next, WC.Dock.Right);
        scrollControls.Children.Add(back);
        scrollControls.Children.Add(next);
        scrollControls.Children.Add(Label("横向浏览档位", 112, W.TextAlignment.Center));
        root.Children.Add(scrollControls);
        root.Children.Add(scroll);
        Content = root;
        scroll.SizeChanged += (_, _) => FitPlot();
        plot.SizeChanged += (_, _) => DrawPlot();
        rail.SizeChanged += (_, _) => DrawRail();
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if (scroll.ScrollableWidth <= 0) return;
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - Math.Sign(e.Delta) * slotWidth);
            e.Handled = true;
        };
        scroll.ScrollChanged += (_, _) =>
        {
            scrollControls.Visibility = scroll.ScrollableWidth > 1 ? W.Visibility.Visible : W.Visibility.Collapsed;
            back.IsEnabled = scroll.HorizontalOffset > 1;
            next.IsEnabled = scroll.HorizontalOffset < scroll.ScrollableWidth - 1;
        };
        rail.MouseLeftButtonDown += (_, e) =>
        {
            long amount = RailAmount(e.GetPosition(rail).X);
            if (amount > 0) AmountSelected?.Invoke(amount);
        };
        rail.ToolTip = "在刻度上点击或拖放，按 1w 设置门槛。";
        HookDrop(rail, e => RailAmount(e.GetPosition(rail).X), true);
    }

    private WC.Button ScrollButton(string label, string description, int direction)
    {
        var button = MP_RaidWealthView.Action(label, () => scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + direction * slotWidth * 2));
        button.MinHeight = 0;
        button.Width = 30;
        button.Margin = button.Padding = new W.Thickness(0);
        button.ToolTip = description;
        W.Automation.AutomationProperties.SetName(button, description);
        return button;
    }

    internal void ShowAmounts(IEnumerable<long> amounts, long active)
    {
        groups = amounts.Where(amount => amount > 0).GroupBy(amount => amount).OrderBy(group => group.Key)
            .Select(group => (group.Key, group.Count())).ToArray();
        selected = active;
        FitPlot();
        DrawRail();
    }

    internal void FocusBar(long amount)
    {
        if (!bars.TryGetValue(amount, out WC.Button button)) return;
        button.Focus();
        button.BringIntoView();
    }

    private void FitPlot()
    {
        double minimum = groups.Length == 0 ? 48 : Math.Max(48, groups.Max(group => Store.Format(group.Amount).Length) * 7 + 10);
        slotWidth = Math.Max(minimum, (scroll.ActualWidth - 37) / Math.Max(1, groups.Length));
        if (!double.IsFinite(slotWidth)) slotWidth = minimum;
        double width = Math.Max(0, Math.Max(scroll.ActualWidth, groups.Length * minimum + 37));
        double height = Math.Max(0, scroll.ActualHeight);
        if (plot.Width != width) plot.Width = width;
        if (plot.Height != height) plot.Height = height;
        DrawPlot();
    }

    private void DrawPlot()
    {
        bars.Clear();
        plot.Children.Clear();
        double bottom = plot.ActualHeight - 20;
        if (plot.ActualWidth < 40 || bottom < 18) return;
        double height = bottom - 10;
        int division = Math.Max(1, (int)Math.Ceiling(groups.Select(g => g.Count).DefaultIfEmpty().Max() / 3d));
        for (int i = 0; i <= 3; i++)
        {
            double y = bottom - i * height / 3;
            Line(plot, 30, y, plot.ActualWidth - 7, y, i == 0 ? (byte)150 : (byte)64);
            Put(plot, Label((i * division).ToString(), 25, W.TextAlignment.Right), 0, y - 8);
        }
        for (int i = 0; i < groups.Length; i++)
        {
            var (amount, count) = groups[i];
            bool active = amount == selected;
            double width = Math.Min(60, slotWidth * .72);
            double x = 30 + slotWidth * (i + .5);
            double rise = height * count / (division * 3d);
            var fill = new WS.Rectangle { Width = width, Height = rise, IsHitTestVisible = false,
                Fill = active ? MP_StudioTheme.Brush(MP_StudioTheme.Active) : MP_StudioTheme.Brush(59, MP_StudioTheme.Accent) };
            Put(plot, fill, x - width / 2, bottom - rise);
            bool countAbove = rise < 23;
            double targetHeight = countAbove ? Math.Min(bottom, rise + 17) : rise;
            var button = MP_RaidWealthView.Action(count.ToString(), () => BandSelected?.Invoke(amount));
            button.Width = width;
            button.Height = targetHeight;
            button.MinHeight = 0;
            button.Margin = button.Padding = new W.Thickness(0);
            button.Background = button.BorderBrush = W.Media.Brushes.Transparent;
            button.Foreground = MP_StudioTheme.Brush(active && !countAbove ? MP_StudioTheme.ActiveText : MP_StudioTheme.Text);
            button.VerticalContentAlignment = countAbove ? W.VerticalAlignment.Top : W.VerticalAlignment.Center;
            string description = $"{Store.Format(amount)} · {count} 台";
            button.ToolTip = new WC.ToolTip { Content = description, Background = BackgroundInk,
                Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Text) };
            W.Automation.AutomationProperties.SetName(button, description);
            Put(plot, button, x - width / 2, bottom - targetHeight);
            if (active) button.Loaded += (_, _) => button.BringIntoView();
            var label = Label(Store.Format(amount), slotWidth, W.TextAlignment.Center);
            if (active) label.Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Accent);
            Put(plot, label, x - slotWidth / 2, bottom + 4);
            HookDrop(button, _ => amount, false);
            bars.Add(amount, button);
        }
    }

    private long RailAmount(double x)
    {
        if (x < 63 || x > rail.ActualWidth - 22) return 0;
        return Math.Clamp((long)Math.Round((x - 63) / Math.Max(1, rail.ActualWidth - 85) * 100,
            MidpointRounding.AwayFromZero), 1, 100) * Store.Wan;
    }

    private void DrawRail(long preview = 0)
    {
        rail.Children.Clear();
        if (rail.ActualWidth < 110) return;
        double span = rail.ActualWidth - 85;
        Put(rail, Label("设置刻度", 54, W.TextAlignment.Left), 6, 8);
        Line(rail, 63, 4, 63 + span, 4, 125);
        foreach (int tick in new[] { 0, 25, 50, 75, 100 })
        {
            double x = 63 + span * tick / 100;
            Line(rail, x, 4, x, 8, 125);
            Put(rail, Label(tick + "w", 42, W.TextAlignment.Center), x - 21, 10);
        }
        if (preview > 0)
        {
            double x = 63 + span * preview / Store.AxisMaximum;
            var label = Label(Store.Format(preview), 42, W.TextAlignment.Center);
            label.Background = MP_StudioTheme.Brush(MP_StudioTheme.Active);
            label.Foreground = MP_StudioTheme.Brush(MP_StudioTheme.ActiveText);
            Put(rail, label, x - 21, 9);
            Line(rail, x, 0, x, 9, 255);
        }
    }

    private void HookDrop(W.UIElement target, Func<W.DragEventArgs, long> amount, bool preview)
    {
        target.AllowDrop = true;
        target.DragOver += (_, e) =>
        {
            long targetAmount = e.Data.GetDataPresent(DragFormat) ? amount(e) : 0;
            if (preview) DrawRail(targetAmount);
            e.Effects = targetAmount > 0 ? W.DragDropEffects.Copy : W.DragDropEffects.None;
            e.Handled = true;
        };
        if (preview) target.DragLeave += (_, _) => DrawRail();
        target.Drop += (_, e) =>
        {
            if (preview) DrawRail();
            long targetAmount = amount(e);
            if (targetAmount > 0 && e.Data.GetData(DragFormat) is string id)
                UnitDropped?.Invoke(id, targetAmount);
            e.Handled = true;
        };
    }

    private static void Put(WC.Canvas parent, W.UIElement child, double x, double y)
    {
        WC.Canvas.SetLeft(child, x);
        WC.Canvas.SetTop(child, y);
        parent.Children.Add(child);
    }

    private static void Line(WC.Canvas parent, double x1, double y1, double x2, double y2, byte opacity)
        => parent.Children.Add(new WS.Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, StrokeThickness = 1,
            Stroke = MP_StudioTheme.Brush(opacity, MP_StudioTheme.Accent), IsHitTestVisible = false });

    private static WC.TextBlock Label(string text, double width, W.TextAlignment alignment) => new()
    {
        Text = text, Width = width, FontSize = 12, TextAlignment = alignment, IsHitTestVisible = false,
        Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Secondary)
    };
}
