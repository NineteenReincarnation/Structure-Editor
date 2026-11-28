using System.ComponentModel;

namespace StructureEditor;

public enum CanvasTool
{
    Place, Select, Rectangle, Erase, Hand, Zoom, Line, RectangleOutline, Fill,
    Circle, CircleOutline, Ellipse, EllipseOutline, Diamond, DiamondOutline,
    Triangle, TriangleOutline, Checkerboard
}

public partial class StructureCanvas : Control
{
    private Catalog catalog;
    private CatalogItem brush;
    private StructureDocument document;
    private StructureIndex index;
    private CanvasTool tool;
    private readonly HashSet<PlacedItem> selection = new(), removals = new();
    private readonly HashSet<Point> visited = new();
    private List<PlacedItem> stamp;
    private Dictionary<PlacedItem, PlacedItem> dragOriginal;
    private List<PlacedItem> selectionBeforeBox;
    private PointF origin, panOrigin;
    private Point lastMouse, panStart, gestureStart, lastGrid;
    private float cellSize = 44;
    private Size previousViewSize;
    private bool panning, painting, erasing, dragging, boxing, rectangle, transaction, spaceHeld;
    private MouseButtons panButton;
    private bool boxAdd;
    private string editLayer;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public Catalog Catalog
    {
        get => catalog;
        set { if (catalog != value) ClearOverviewSprites(); catalog = value; RebuildIndex(); }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public StructureDocument Document { get => document; set { document = value; selection.Clear(); Selected = null; RebuildIndex(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public CatalogItem Brush
    {
        get => brush;
        set { brush = value; BrushDormant = value?.CanBeDormant == true ? false : null; }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string BrushStuff { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int BrushRotation { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool? BrushDormant { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public CanvasTool Tool
    {
        get => tool;
        set
        {
            if (rectangle && tool != value) EndGesture();
            tool = value; stamp = null; ClearPastePreview();
            if (value is not (CanvasTool.Select or CanvasTool.Hand or CanvasTool.Zoom) && selection.Count > 0) ClearSelection();
            RefreshToolCursor();
            ToolChanged?.Invoke(); Invalidate();
        }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool SelectionMode { get => Tool == CanvasTool.Select; set => Tool = value ? CanvasTool.Select : CanvasTool.Place; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string EditLayer { get => editLayer; set { editLayer = value; ClearSelection(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool ShowGrid { get; set; } = true;
    public HashSet<string> VisibleLayers { get; } = new() { "Terrain", "Building", "Pawn", "Marker" };
    public PlacedItem Selected { get; private set; }
    public IReadOnlyCollection<PlacedItem> Selection => selection;
    public bool HasStamp => stamp?.Count > 0;
    public event Action BeforeChange, Changed, SelectionChanged, ToolChanged;
    public event Action<string> Hint;
    protected virtual Keys InputModifiers => ModifierKeys;

    private void RefreshToolCursor() =>
        Cursor = spaceHeld || Tool == CanvasTool.Hand && !pickingMirrorAxis ? Cursors.Hand :
            pickingMirrorAxis || Tool == CanvasTool.Zoom || SurfaceStroke.IsDragTool(Tool) ? Cursors.Cross : Cursors.Default;

    public StructureCanvas()
    {
        SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
        DoubleBuffered = true; BackColor = MP_StudioTheme.Canvas; Dock = DockStyle.Fill; TabStop = true;
        Resize += (_, _) =>
        {
            if (origin == PointF.Empty) CenterView();
            else if (!previousViewSize.IsEmpty) origin = new(origin.X + (Width - previousViewSize.Width) / 2f, origin.Y + (Height - previousViewSize.Height) / 2f);
            previousViewSize = ClientSize; Invalidate();
        };
    }
    private void RebuildIndex()
    {
        ClearCameraPreviews();
        index = new StructureIndex(Catalog);
        if (Document != null && Catalog != null) foreach (var item in Document.Items) index.Add(item);
        removals.Clear(); solidDirty = true; exposedDeck = null; vacuumOverlay = null; roofOverlay = null;
        platformEdgeChunks.Clear();
        ClearTerrainCache(); ClearPastePreview(); Invalidate();
    }
    internal (PointF Origin, float Scale) CaptureView() => (origin, cellSize);
    internal void RestoreView(PointF position, float scale) { FinishZoomPreview(); origin = position; cellSize = scale; Invalidate(); }
    public void CenterView() => CenterItems(Document?.Items.Where(i => VisibleLayers.Contains(i.Kind)));
    public void CenterSelection() => CenterItems(selection.Count > 0 ? selection : Document?.Items.Where(i => VisibleLayers.Contains(i.Kind)));
    public void GoToOrigin() { FinishZoomPreview(); origin = new(Width / 2f, Height / 2f); Invalidate(); }
    private void CenterItems(IEnumerable<PlacedItem> items)
    {
        FinishZoomPreview();
        var visible = items?.ToList();
        if (visible?.Count > 0 && Catalog != null)
        {
            RectangleF bounds = VisualBounds(visible[0]);
            foreach (var item in visible.Skip(1)) bounds = RectangleF.Union(bounds, VisualBounds(item));
            cellSize = Math.Clamp(Math.Min(Math.Max(1, Width - 96f) / Math.Max(1, bounds.Width), Math.Max(1, Height - 96f) / Math.Max(1, bounds.Height)), 1, 80);
            origin = new(Width / 2f - (bounds.Left + bounds.Width / 2) * cellSize, Height / 2f + (bounds.Top + bounds.Height / 2) * cellSize);
        }
        else origin = new(Width / 2f, Height / 2f);
        Invalidate();
    }
    private RectangleF VisualBounds(PlacedItem item) => VisualBounds(item, Catalog.Find(item.Kind, item.DefName));

    private RectangleF VisualBounds(PlacedItem item, CatalogItem entry)
    {
        Rectangle cells = StructureDocument.Footprint(item, Catalog);
        RectangleF result = new(cells.Left - .5f, cells.Top - .5f, cells.Width, cells.Height);
        if (entry == null || StructureDocument.IsSurface(item.Kind) || item.Kind == "Marker") return result;
        float w = entry.DrawX, h = entry.DrawZ;
        if (item.Rotation % 2 != 0 && entry.Rotatable && entry.GraphicClass != "Graphic_Multi" && !entry.Linked) (w, h) = (h, w);
        float x = cells.Left + (cells.Width - 1) / 2f, z = cells.Top + (cells.Height - 1) / 2f;
        result = RectangleF.Union(result, new(x + entry.OffsetX - w / 2, z + entry.OffsetZ - h / 2, w, h));
        if (!string.IsNullOrEmpty(entry.TopTexture)) result = RectangleF.Union(result, new(x - entry.TopSize / 2, z - entry.TopSize / 2, entry.TopSize, entry.TopSize));
        return result;
    }
    internal RectangleF VisualScreenBounds(PlacedItem item)
    {
        return VisualScreenBounds(VisualBounds(item));
    }
    private RectangleF VisualScreenBounds(RectangleF bounds)
    {
        PointF corner = Screen(bounds.Left, bounds.Bottom);
        return new(corner.X, corner.Y, bounds.Width * cellSize, bounds.Height * cellSize);
    }
    private Rectangle BoundsFor(IEnumerable<PlacedItem> items)
    {
        Rectangle bounds = Rectangle.Empty; bool first = true;
        foreach (var item in items) { var r = StructureDocument.Footprint(item, Catalog); bounds = first ? r : Rectangle.Union(bounds, r); first = false; }
        return bounds;
    }
    private Point Grid(Point p) => new((int)Math.Floor((p.X - origin.X) / cellSize + .5f), (int)Math.Floor((origin.Y - p.Y) / cellSize + .5f));
    private PointF Screen(float x, float z) => new(origin.X + x * cellSize, origin.Y - z * cellSize);
    internal Point ClientFromCell(Point cell) => Point.Round(Screen(cell.X, cell.Y));
    private RectangleF ScreenRect(Rectangle grid)
    {
        PointF p = Screen(grid.X - .5f, grid.Bottom - .5f);
        return new(p.X, p.Y, grid.Width * cellSize, grid.Height * cellSize);
    }
    private static Rectangle Between(Point a, Point b) => Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);
    private bool Editable(PlacedItem item) => VisibleLayers.Contains(item.Kind) && (EditLayer == null || EditLayer == item.Kind);
    private PlacedItem At(Point cell, bool respectLayer = true)
    {
        string layer = respectLayer ? EditLayer : null;
        var item = index.Hit(cell, layer);
        if (item != null && VisibleLayers.Contains(item.Kind)) return item;
        return (layer == null || layer == "Terrain") && VisibleLayers.Contains("Terrain") ? index.Terrain.GetValueOrDefault(cell) : null;
    }
    public bool CanPlace(PlacedItem item, PlacedItem except = null) => index.CanPlace(new[] { item }, except == null ? null : new() { except }, StructureDocument.IsSurface(item.Kind) && except == null, replaceSameBuildings: except == null);

    internal void UseMarkerBrush(string name)
    {
        if (Document == null) return;
        if (string.IsNullOrWhiteSpace(name) || index.Markers.ContainsKey(name))
            throw new InvalidOperationException("请输入结构中尚未使用的锚点名称。");
        Brush = new CatalogItem { Kind = "Marker", DefName = name, Label = "命名锚点", Pack = "结构工程", Rotatable = false };
        BrushRotation = 0;
        BrushStuff = null;
        Tool = CanvasTool.Place;
        Focus();
        Hint?.Invoke("点击目标格放置锚点：" + name);
    }

    internal void RenameSelectedMarker(string name)
    {
        if (Selected?.Kind != "Marker" || selection.Count != 1 || Selected.DefName == name) return;
        var marker = Selected;
        if (string.IsNullOrWhiteSpace(name)
            || index.Markers.TryGetValue(name, out var existing) && existing != marker)
            throw new InvalidOperationException("请输入结构中尚未使用的锚点名称。");
        var facing = index.Markers.GetValueOrDefault(marker.DefName + ".Facing");
        string facingName = name + ".Facing";
        if (facing != null && index.Markers.TryGetValue(facingName, out existing) && existing != facing)
            throw new InvalidOperationException("该锚点的朝向名称已被使用：" + facingName);
        BeforeEdit();
        index.Remove(marker);
        marker.DefName = name;
        index.Add(marker);
        if (facing != null)
        {
            index.Remove(facing);
            facing.DefName = facingName;
            index.Add(facing);
        }
        EndGesture();
    }
    private void SelectItems(IEnumerable<PlacedItem> items)
    {
        ICollection<PlacedItem> next = items as ICollection<PlacedItem> ?? items.ToArray();
        if (selection.SetEquals(next)) return;
        if (selection.Any(item => item.Kind == "Marker") || next.Any(item => item.Kind == "Marker"))
            ClearCameraPreviews();
        selection.Clear();
        foreach (var item in next) selection.Add(item);
        Selected = selection.LastOrDefault();
        if (selection.Count > 0) MP_UiSound.Play(MP_UiSound.Cue.Select);
        SelectionChanged?.Invoke();
        Invalidate();
    }
    public void ClearSelection()
    {
        if (selection.Count != 0 || Selected != null)
            SelectItems(Array.Empty<PlacedItem>());
    }
    public void SelectAll() { Tool = CanvasTool.Select; SelectItems(Document.Items.Where(Editable)); }
    // Alt + left click selects all placements of the same XML thing definition,
    // not the same material, rotation or current selection rectangle.
    public int MP_SelectMatchingDefinition(PlacedItem item)
    {
        if (item == null || Document == null) return 0;
        Tool = CanvasTool.Select;
        SelectItems(Document.Items.Where(candidate =>
            candidate.Kind == item.Kind &&
            string.Equals(candidate.DefName, item.DefName, StringComparison.Ordinal)));
        return selection.Count;
    }
    public void SelectArea(Rectangle bounds, bool additive = false)
    {
        var items = Document.Items.Where(i => Editable(i) && bounds.IntersectsWith(StructureDocument.Footprint(i, Catalog))).ToList();
        if (additive) items.InsertRange(0, selection);
        SelectItems(items);
    }
    public void Cancel()
    {
        pickingMirrorAxis = false;
        RefreshToolCursor();
        if (dragging && dragOriginal != null)
        {
            foreach (var item in selection) { index.Remove(item); MarkChanged(item); }
            foreach (var pair in dragOriginal) { CopyState(pair.Key, pair.Value); index.Add(pair.Key); MarkChanged(pair.Key); }
        }
        bool committedStroke = transaction && !dragging;
        EndGesture(); stamp = null; ClearPastePreview(); ClearSelection();
        if (committedStroke) Hint?.Invoke("已结束当前笔画；可用 Ctrl+Z 撤销。");
    }
    public void FinishEdit() => EndGesture();
    private void BeforeEdit()
    {
        if (transaction) return;
        FinishZoomPreview(); ClearCameraPreviews();
        BeforeChange?.Invoke(); transaction = true;
    }
    private void EndGesture()
    {
        if (removals.Count > 0) { Document.Items.RemoveAll(removals.Contains); removals.Clear(); }
        bool changed = transaction;
        if (panning) ReleasePanScratch();
        transaction = painting = erasing = dragging = boxing = rectangle = panning = false;
        dragStroke = null;
        Capture = false; dragOriginal = null; visited.Clear();
        if (changed) { Changed?.Invoke(); SelectionChanged?.Invoke(); }
        Invalidate();
    }
    private void RemoveItem(PlacedItem item)
    {
        BeforeEdit(); index.Remove(item); removals.Add(item); selection.Remove(item); MarkChanged(item);
        if (Selected == item) Selected = selection.LastOrDefault();
    }
    private void AddItem(PlacedItem item)
    {
        BeforeEdit(); Document.Items.Add(item); index.Add(item); MarkChanged(item);
    }
    private void PaintAt(Point cell)
    {
        if (!visited.Add(cell)) return;
        if (erasing || Tool == CanvasTool.Erase) { EraseAt(cell); return; }
        if (HasStamp) { PlaceStamp(cell); return; }
        if (Brush == null || !VisibleLayers.Contains(Brush.Kind)) return;
        if (StructureDocument.IsSurface(Brush.Kind))
        {
            if (SetSurface(cell, SurfaceCells, Brush)) MarkSurfaceChanged(Brush.Kind, new(cell, new Size(1, 1)));
            return;
        }
        if (IsWallBrush)
        {
            if (MirrorMode == SurfaceMirrorMode.EightWay)
            {
                if (!PaintWallOctants(cell)) Hint?.Invoke("镜像位置冲突，整组未放置。");
            }
            else if (!PaintWallAt(cell)) Hint?.Invoke("该格已占用。");
            return;
        }
        var item = CreateBrushPlacement(cell);
        var next = MirrorPlacements([item], out bool compatible);
        if (!compatible) { Hint?.Invoke("该建筑无法交换长宽，整组未放置。"); return; }
        if (!index.CanPlace(next, replaceSameBuildings: true))
        {
            Hint?.Invoke(MirrorMode != SurfaceMirrorMode.Off ? "镜像位置冲突，整组未放置。"
                : item.Kind == "Marker" ? "此锚点名称已存在。" : "占地重叠，未放置。");
            return;
        }
        var replaced = index.ReplacedBuildings(next);
        if (replaced.Count == next.Count && next.All(placement => replaced.Any(existing =>
            existing.DefName == placement.DefName && SamePlacement(existing, placement)))) return;
        foreach (var oldBuilding in replaced) RemoveItem(oldBuilding);
        foreach (var placement in next) AddItem(placement);
    }
    private PlacedItem CreateBrushPlacement(Point cell) => new()
    {
        Kind = Brush.Kind, DefName = Brush.DefName, Stuff = BrushStuff, Rotation = BrushRotation,
        X = cell.X, Z = cell.Y, StartDormant = Brush.CanBeDormant ? BrushDormant : null
    };
    private static bool SamePlacement(PlacedItem existing, PlacedItem item) =>
        existing.X == item.X && existing.Z == item.Z && existing.Rotation == item.Rotation && existing.Stuff == item.Stuff
        && existing.StartDormant == item.StartDormant && existing.Modifiers.SequenceEqual(item.Modifiers);
    private void PaintLine(Point from, Point to)
    {
        foreach (Point cell in SurfaceStroke.WalkLine(from, to)) PaintStrokePoint(cell);
    }
    public void PaintRectangle(Rectangle cells)
    {
        if (Brush?.SupportsGridBrush != true && Tool != CanvasTool.Erase) { Hint?.Invoke("矩形笔刷用于单格墙、地板和屋顶。"); return; }
        if (cells.IsEmpty || cells.Width <= 0 || cells.Height <= 0) return;
        if (Tool != CanvasTool.Erase)
        {
            CanvasTool tool = Tool == CanvasTool.RectangleOutline ? Tool : CanvasTool.Rectangle;
            ApplyGridStroke(surfaceMirror.Expand(SurfaceStroke.Build(tool, cells.Location, new(cells.Right - 1, cells.Bottom - 1))));
            EndGesture();
            return;
        }
        if ((long)cells.Width * cells.Height > SurfaceStroke.MaxCells) { Hint?.Invoke("擦除范围过大，请分区域操作。"); return; }
        visited.Clear();
        foreach (Point cell in cells.GetCells()) PaintAt(cell);
        EndGesture();
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        FinishZoomPreview();
        base.OnMouseDown(e); Focus(); lastMouse = e.Location;
        if (panning) return;
        if (e.Button == MouseButtons.Middle ||
            (spaceHeld || Tool == CanvasTool.Hand && !pickingMirrorAxis) && e.Button == MouseButtons.Left)
        {
            panning = true; panButton = e.Button; panStart = e.Location; panOrigin = origin;
            Capture = true;
            Invalidate();
            return;
        }
        if (Document == null || Catalog == null) return;
        if (pickingMirrorAxis && e.Button is MouseButtons.Left or MouseButtons.Right)
        {
            pickingMirrorAxis = false;
            if (e.Button == MouseButtons.Left)
            {
                SetMirrorAxis(MirrorAxisAt(e.Location));
                if (MirrorMode == SurfaceMirrorMode.Off) SetMirrorMode(SurfaceMirrorMode.FourWay);
            }
            RefreshToolCursor();
            Invalidate();
            return;
        }
        if (Tool == CanvasTool.Zoom && e.Button == MouseButtons.Left) { ZoomAt(e.Location, (InputModifiers & Keys.Alt) != 0 ? 1 / 1.2f : 1.2f, interactive: true); return; }
        gestureStart = lastGrid = Grid(e.Location); visited.Clear();
        if (e.Button == MouseButtons.Right)
        {
            if (selection.Count > 0) { DeleteSelected(); return; }
            erasing = true; Capture = true; PaintAt(lastGrid); Invalidate(); return;
        }
        if (e.Button != MouseButtons.Left) return;
        if ((InputModifiers & Keys.Alt) != 0)
        {
            PlacedItem matching = At(lastGrid);
            if (matching != null)
            {
                int count = MP_SelectMatchingDefinition(matching);
                Hint?.Invoke($"已选中 {count} 个 {matching.DefName}（当前 XML 中同类对象）");
                MP_UiSound.Play(MP_UiSound.Cue.Confirm);
            }
            return;
        }
        bool shapeBrush = CanUseGridBrush && SurfaceStroke.IsDragTool(Tool);
        bool gridBrush = shapeBrush || CanUseGridBrush && (Tool is CanvasTool.Place or CanvasTool.Fill);
        if (!gridBrush && e.Clicks >= 2 && InputModifiers == Keys.None && PickBrushAt(lastGrid)) return;
        bool shift = (InputModifiers & Keys.Shift) != 0, ctrl = (InputModifiers & Keys.Control) != 0;
        if (shift || ctrl && !shapeBrush || Tool == CanvasTool.Select)
        {
            var hit = At(lastGrid);
            if (shift || hit == null)
            {
                boxing = true; boxAdd = shift || ctrl; selectionBeforeBox = boxAdd ? selection.ToList() : new();
                Capture = true; Invalidate(); return;
            }
            if (ctrl) { Tool = CanvasTool.Select; var next = selection.ToList(); if (!next.Remove(hit)) next.Add(hit); SelectItems(next); return; }
            if (!selection.Contains(hit)) SelectItems(new[] { hit });
            Selected = hit; SelectionChanged?.Invoke();
            dragging = true; dragOriginal = selection.ToDictionary(i => i, i => i.Copy()); Capture = true;
        }
        else if (SurfaceStroke.IsDragTool(Tool))
        {
            if (!CanUseGridBrush) { Hint?.Invoke("先选择可见的单格墙、地板或屋顶，再拖出形状。"); return; }
            rectangle = true; Capture = true;
        }
        else if (Tool == CanvasTool.Fill)
        {
            FillSurface(lastGrid);
        }
        else
        {
            painting = true; Capture = true; PaintStrokePoint(lastGrid);
            MP_UiSound.Play(MP_UiSound.Cue.Place);
        }
        Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); Point previousMouse = lastMouse; lastMouse = e.Location;
        if (panning) { MovePan(e.Location); return; }
        if (Catalog == null || Document == null) return;
        if (pickingMirrorAxis) { Invalidate(); return; }
        Point grid = Grid(e.Location);
        if (grid == lastGrid) return;
        Hint?.Invoke($"({grid.X}, {grid.Y})  ·  {cellSize / 44:P0}  ·  选中 {selection.Count}  ·  " + (HasStamp ? "Q 逆时针 / E 顺时针旋转 · 左键放置" : "Shift 框选 / 空格拖动平移"));
        if (rectangle)
        {
            Rectangle previous = SurfacePreviewUpdate(GetDragStroke(lastGrid));
            Rectangle next = SurfacePreviewUpdate(GetDragStroke(grid));
            lastGrid = grid;
            Invalidate(Rectangle.Union(previous, next));
            return;
        }
        if (!erasing && !painting && !dragging && !boxing)
        {
            lastGrid = grid;
            if (Tool is CanvasTool.Select or CanvasTool.Hand or CanvasTool.Zoom) return;
            if (!HasStamp && CanUseGridBrush && MirrorMode == SurfaceMirrorMode.Off &&
                (Tool is CanvasTool.Place or CanvasTool.Fill || SurfaceStroke.IsDragTool(Tool)))
            {
                int size = Tool is CanvasTool.Place or CanvasTool.Line ? SurfaceBrushSize : 1;
                Point previous = Grid(previousMouse);
                Invalidate(GridBrushPreviewBounds(previous, size));
                Invalidate(GridBrushPreviewBounds(grid, size));
                return;
            }
        }
        if (erasing || painting && !HasStamp && Brush?.Kind != "Marker"
            && (StructureDocument.IsSurface(Brush?.Kind) || Brush?.Width == 1 && Brush?.Height == 1)) PaintLine(lastGrid, grid);
        if (dragging && dragOriginal != null)
        {
            var next = dragOriginal.Values.Select(i => { var c = i.Copy(); c.X += grid.X - gestureStart.X; c.Z += grid.Y - gestureStart.Y; return c; }).ToList();
            Transform(next, finish: false);
        }
        lastGrid = grid; Invalidate();
    }

    private Rectangle GridBrushPreviewBounds(Point center, int size)
    {
        int radius = size / 2;
        var bounds = ScreenRect(new(center.X - radius, center.Y - radius, radius * 2 + 1, radius * 2 + 1));
        bounds.Inflate(2, 2);
        return Rectangle.Ceiling(bounds);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (panning)
        {
            if (e.Button == panButton) { MovePan(e.Location); EndGesture(); }
            return;
        }
        if (e.Button == MouseButtons.Left && boxing)
        {
            Rectangle area = Between(gestureStart, Grid(e.Location));
            var items = Document.Items.Where(i => Editable(i) && area.IntersectsWith(StructureDocument.Footprint(i, Catalog))).ToList();
            if (boxAdd) items.InsertRange(0, selectionBeforeBox);
            Tool = CanvasTool.Select;
            SelectItems(items);
        }
        if (e.Button == MouseButtons.Left && rectangle)
        {
            ApplyGridStroke(GetDragStroke(Grid(e.Location)));
            if (transaction) MP_UiSound.Play(MP_UiSound.Cue.Place);
        }
        EndGesture();
    }

    private void MovePan(Point pointer)
    {
        PointF next = new(panOrigin.X + (pointer.X - panStart.X), panOrigin.Y + (pointer.Y - panStart.Y));
        if (next == origin) return;
        origin = next;
        Invalidate();
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta != 0) ZoomAt(e.Location, MathF.Pow(1.15f, e.Delta / 120f), interactive: true);
    }
    private void ZoomAt(Point position, float factor, bool interactive = false)
    {
        float old = cellSize; cellSize = Math.Clamp(cellSize * factor, 1, 112);
        if (!interactive) FinishZoomPreview();
        if (cellSize == old) return;
        if (interactive && Document != null && Catalog != null &&
            !transaction && !panning && !rectangle && !painting && !erasing && !dragging && !boxing && !pickingMirrorAxis)
            BeginZoomPreview(position, outward: cellSize < old);
        origin = new(position.X + (origin.X - position.X) * cellSize / old, position.Y + (origin.Y - position.Y) * cellSize / old); Invalidate();
        if (panning) { panStart = position; panOrigin = origin; }
    }
    public void ZoomAtCenter(float factor, bool actualSize = false) => ZoomAt(new(Width / 2, Height / 2), actualSize ? 44 / cellSize : factor);
    internal void ZoomBy(float factor) => ZoomAt(new(Width / 2, Height / 2), factor, interactive: true);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space) { spaceHeld = true; RefreshToolCursor(); e.Handled = true; }
        if (rectangle && e.KeyCode == Keys.ControlKey) Invalidate();
        base.OnKeyDown(e);
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space) { spaceHeld = false; RefreshToolCursor(); e.Handled = true; }
        if (rectangle && e.KeyCode == Keys.ControlKey) Invalidate();
        base.OnKeyUp(e);
    }
    protected override void OnLostFocus(EventArgs e) { spaceHeld = false; RefreshToolCursor(); base.OnLostFocus(e); }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && (painting || erasing || dragging || boxing || rectangle || panning)) EndGesture();
    }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Space || base.IsInputKey(keyData);
    private static void CopyState(PlacedItem target, PlacedItem source) { target.X = source.X; target.Z = source.Z; target.Rotation = source.Rotation; target.Stuff = source.Stuff; target.StartDormant = source.StartDormant; }
    private bool Transform(List<PlacedItem> next, bool finish = true)
    {
        var originals = selection.ToList();
        if (!index.CanPlace(next, selection)) { Hint?.Invoke("与其他对象冲突，整组修改未应用。"); return false; }
        if (originals.Zip(next).All(p => p.First.X == p.Second.X && p.First.Z == p.Second.Z && p.First.Rotation == p.Second.Rotation && p.First.Stuff == p.Second.Stuff && p.First.StartDormant == p.Second.StartDormant)) return true;
        BeforeEdit();
        foreach (var original in originals) { index.Remove(original); MarkChanged(original); }
        for (int i = 0; i < next.Count; i++) { CopyState(originals[i], next[i]); index.Add(originals[i]); MarkChanged(originals[i]); }
        if (finish) EndGesture(); Invalidate(); return true;
    }
    private List<PlacedItem> Rotated(IEnumerable<PlacedItem> items, Point pivot, int turns)
    {
        return items.Select(i =>
        {
            var n = i.Copy(); int x = n.X - pivot.X, z = n.Z - pivot.Y;
            for (int t = 0; t < turns; t++) (x, z) = (z, -x);
            n.X = pivot.X + x; n.Z = pivot.Y + z;
            if (Catalog.Find(n.Kind, n.DefName)?.Rotatable == true) n.Rotation = (n.Rotation + turns) % 4;
            return n;
        }).ToList();
    }
    public void Rotate() => Rotate(1);
    public void Rotate(int turns)
    {
        turns = (turns % 4 + 4) % 4;
        if (HasStamp) stamp = Rotated(stamp, Point.Empty, turns);
        else if (selection.Count > 0) Transform(Rotated(selection, new(Selected.X, Selected.Z), turns));
        else if (Brush?.Rotatable == true) { BrushRotation = (BrushRotation + turns) % 4; SelectionChanged?.Invoke(); }
        Invalidate();
    }
    public void DeleteSelected()
    {
        var targets = selection.SelectMany(MirrorDeletionTargets).Distinct().ToArray();
        foreach (var item in targets) RemoveItem(item);
        Selected = null; EndGesture(); SelectionChanged?.Invoke();
    }
    public void MoveSelected(int dx, int dz)
    {
        if (selection.Count == 0) return;
        Transform(selection.Select(i => { var n = i.Copy(); n.X += dx; n.Z += dz; return n; }).ToList());
    }
    public void ApplyProperties(int x, int z, int rotation, string stuff, bool? startDormant = null, bool applyDormancy = false)
    {
        if (Selected == null) return;
        int dx = x - Selected.X, dz = z - Selected.Z, turns = (rotation - Selected.Rotation + 4) % 4;
        var next = Rotated(selection, new(Selected.X, Selected.Z), turns);
        foreach (var item in next)
        {
            item.X += dx; item.Z += dz;
            var entry = Catalog.Find(item.Kind, item.DefName);
            if (entry?.MaterialCategories.Count > 0 && Catalog.MaterialsFor(entry).Any(m => m.DefName == stuff)) item.Stuff = stuff;
            if (applyDormancy && entry?.CanBeDormant == true) item.StartDormant = startDormant;
        }
        Transform(next);
    }
    public void SetSelectionDormancy(bool? dormant)
    {
        if (Selected == null) return;
        Transform(selection.Select(i => { var copy = i.Copy(); if (Catalog.Find(i.Kind, i.DefName)?.CanBeDormant == true) copy.StartDormant = dormant; return copy; }).ToList());
    }
    public void SetSelectionMaterial(string stuff)
    {
        if (Selected == null) return;
        Transform(selection.Select(i => { var copy = i.Copy(); var entry = Catalog.Find(i.Kind, i.DefName);
            if (entry?.MaterialCategories.Count > 0 && Catalog.MaterialsFor(entry).Any(m => m.DefName == stuff)) copy.Stuff = stuff;
            return copy; }).ToList());
    }
    public void SetSelectionRotation(int rotation)
    {
        if (Selected != null) Transform(Rotated(selection, new(Selected.X, Selected.Z), (rotation - Selected.Rotation + 4) % 4));
    }
    public List<PlacedItem> CopySelection()
    {
        if (Selected == null) return new();
        return selection.Select(i => { var n = i.Copy(); n.X -= Selected.X; n.Z -= Selected.Z; return n; }).ToList();
    }
    public void SetStamp(IEnumerable<PlacedItem> items)
    {
        var copies = items.Select(i => i.Copy()).ToList(); Tool = CanvasTool.Place; stamp = copies; ClearSelection(); ToolChanged?.Invoke(); Invalidate();
    }
    private List<PlacedItem> StampAt(Point cell, out bool compatible) => MirrorPlacements(stamp.Select(i =>
    {
        var copy = i.Copy();
        copy.X += cell.X; copy.Z += cell.Y;
        return copy;
    }).ToList(), out compatible);
    public bool PlaceStamp(Point cell)
    {
        if (!HasStamp) return false;
        var next = StampAt(cell, out bool compatible);
        if (!compatible) { Hint?.Invoke("粘贴内容含无法交换长宽的建筑，整组未放置。"); return false; }
        if (!index.CanPlace(next, replaceTerrain: true, replaceSameBuildings: true)) { Hint?.Invoke("粘贴位置冲突，未放置。"); return false; }
        // Validate the entire stamp first, then replace whole old buildings in one undo step.
        foreach (var oldBuilding in index.ReplacedBuildings(next)) RemoveItem(oldBuilding);
        foreach (var item in next)
        {
            var surfaces = item.Kind == "Roof" ? index.Roofs : index.Terrain;
            if (StructureDocument.IsSurface(item.Kind) && surfaces.TryGetValue(new(item.X, item.Z), out var old)) RemoveItem(old);
            AddItem(item);
        }
        SelectItems(next); if (!painting) EndGesture(); return true;
    }
    public void Eyedropper()
    {
        PickBrushAt(Grid(lastMouse));
    }
    private bool PickBrushAt(Point cell)
    {
        var item = At(cell, respectLayer: EditLayer is "Roof" or "Marker"); if (item == null || item.Kind == "Marker") return false;
        FinishEdit();
        Brush = Catalog.Find(item.Kind, item.DefName); BrushStuff = item.Stuff; BrushRotation = item.Rotation; BrushDormant = item.StartDormant;
        Tool = CanvasTool.Place; ClearSelection(); SelectionChanged?.Invoke();
        Focus(); Hint?.Invoke("已吸取 " + (Brush?.Label ?? item.DefName) + "，左键继续放置。");
        return true;
    }
}
