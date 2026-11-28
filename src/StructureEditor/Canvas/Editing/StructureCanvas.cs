using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace StructureEditor;

public partial class StructureCanvas
{
    private bool showTurretExplosionRanges;
    private bool showProximityRanges;
    private bool showShieldRanges;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowProximityRanges
    {
        get => showProximityRanges;
        set
        {
            if (showProximityRanges == value) return;
            showProximityRanges = value;
            Invalidate();
        }
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowShieldRanges
    {
        get => showShieldRanges;
        set
        {
            if (showShieldRanges == value) return;
            showShieldRanges = value;
            Invalidate();
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowTurretExplosionRanges
    {
        get => showTurretExplosionRanges;
        set { if (showTurretExplosionRanges == value) return; showTurretExplosionRanges = value; Invalidate(); }
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool AsyncTextures { get; set; }
    private bool exportingPreview;
    private CachedTexture SceneTexture(string path, int rotation = 2,
        HashSet<(string Path, int Rotation)> waiting = null)
    {
        if (!AsyncTextures || exportingPreview) return Catalog.Textures?.Get(path, rotation);
        var texture = Catalog.Textures?.Request(path, rotation);
        if (texture == null && !string.IsNullOrWhiteSpace(path))
        {
            waiting?.Add((path, rotation));
            if (capturingCanvasSnapshot) snapshotTextureRequests.Add((path, rotation));
        }
        return texture;
    }
    public void RefreshTextures() { ClearTerrainCache(); ClearPastePreview(); ClearCameraPreviews(); Invalidate(); }
    internal void ApplyDecodedTextures()
    {
        if (Catalog?.Textures is { } textures)
        {
            bool terrainChanged = terrainTextureRequests.Any(textures.IsReady);
            if (terrainChanged) ClearTerrainCache();
            if (terrainChanged || snapshotTextureRequests.Any(textures.IsReady)) ClearCameraPreviews();
            if (pasteTextureRequests.Any(textures.IsReady)) ClearPastePreview();
        }
        Invalidate();
    }
    private List<PlacedItem> solids = new();
    private bool solidDirty = true;
    private void MarkChanged(PlacedItem item)
    {
        if (StructureDocument.IsSurface(item.Kind))
        { MarkSurfaceChanged(item.Kind, new(item.X, item.Z, 1, 1)); return; }
        if (item.Kind != "Marker") { exposedDeck = null; vacuumOverlay = null; }
        solidDirty = true;
    }
    private void MarkSurfaceChanged(string kind, Rectangle cells)
    {
        exposedDeck = null;
        vacuumOverlay = null;
        if (kind == "Terrain") InvalidateTerrain(cells);
        else roofOverlay = null;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.None; g.InterpolationMode = InterpolationMode.Bilinear;
        if (Catalog == null || Document == null) return;
        bool zoomPreviewDrawn = DrawZoomPreview(g, e.ClipRectangle);
        if (!zoomPreviewDrawn && !DrawPanPreview(g, e.ClipRectangle))
            DrawCanvasBase(g, e.ClipRectangle, ShowGrid && cellSize >= 12);
        if (selection.Count > 0)
        {
            using Pen highlight = new(Color.FromArgb(255, 211, 115), 2);
            if (selection.Count <= 256)
                foreach (var item in selection) { var r = ScreenRect(StructureDocument.Footprint(item, Catalog)); if (r.IntersectsWith(ClientRectangle)) g.DrawRectangle(highlight, r.X, r.Y, r.Width, r.Height); }
            else { var r = ScreenRect(BoundsFor(selection)); g.DrawRectangle(highlight, r.X, r.Y, r.Width, r.Height); }
        }
        DrawSurfaceMirrorAxes(g, e.ClipRectangle);
        if (pickingMirrorAxis || zoomPreviewDrawn) return;
        if (rectangle)
        {
            DrawSurfaceStrokePreview(g, GetDragStroke(Grid(lastMouse)), e.ClipRectangle);
        }
        else if (boxing)
        {
            Rectangle cells = Between(gestureStart, Grid(lastMouse)); RectangleF box = ScreenRect(cells);
            Color color = Color.FromArgb(106, 199, 225);
            using SolidBrush fill = new(Color.FromArgb(42, color)); using Pen edge = new(color, 2) { DashStyle = DashStyle.Dash };
            g.FillRectangle(fill, box);
            g.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
            TextRenderer.DrawText(g, $"{cells.Width} × {cells.Height} 框选", Font, Point.Round(new(box.X + 5, box.Y + 5)), Color.White, Color.FromArgb(37, 53, 60));
        }
        else if (!panning && (erasing || Tool is CanvasTool.Place or CanvasTool.Fill or CanvasTool.Erase || SurfaceStroke.IsDragTool(Tool)) && ClientRectangle.Contains(lastMouse))
        {
            Point p = Grid(lastMouse);
            if (erasing || Tool == CanvasTool.Erase)
            {
                var hit = EraseSource(p);
                using SolidBrush tint = new(Color.FromArgb(100, Color.IndianRed));
                if (hit == null) g.FillRectangle(tint, ScreenRect(new(p.X, p.Y, 1, 1)));
                else
                    foreach (var target in MirrorDeletionTargets(hit).Distinct())
                        g.FillRectangle(tint, ScreenRect(StructureDocument.Footprint(target, Catalog)));
            }
            else if (HasStamp)
            {
                var items = StampAt(p, out bool compatible);
                bool valid = compatible && index.CanPlace(items, replaceTerrain: true, replaceSameBuildings: true);
                if (MirrorMode == SurfaceMirrorMode.Off) DrawPasteContents(g, p, e.ClipRectangle);
                else
                {
                    var previewIndex = new StructureIndex(Catalog);
                    foreach (var item in items) previewIndex.Add(item);
                    foreach (var item in items.OrderBy(StructureDocument.DrawOrder).ThenByDescending(item => item.Z))
                        if (VisibleLayers.Contains(item.Kind) && VisualScreenBounds(item).IntersectsWith(e.ClipRectangle))
                            DrawItem(g, item, .85f, previewIndex);
                }
                if (ShowTurretExplosionRanges && VisibleLayers.Contains("Building"))
                    foreach (var item in items) DrawTurretExplosionRange(g, item, e.ClipRectangle, preview: true);
                if (VisibleLayers.Contains("Building"))
                {
                    if (ShowTurretFiringRanges)
                        foreach (var item in items) DrawTurretFiringRange(g, item, e.ClipRectangle, preview: true);
                    if (ShowProximityRanges)
                        foreach (var item in items) DrawProximityRange(g, item, e.ClipRectangle, preview: true);
                    if (ShowShieldRanges)
                        foreach (var item in items) DrawShieldRange(g, item, e.ClipRectangle, preview: true);
                }
                using Pen edge = new(valid ? Color.LightGreen : Color.IndianRed, 2);
                var box = ScreenRect(BoundsFor(items)); g.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
                TextRenderer.DrawText(g, $"粘贴 {items.Count} 项 · Q/E 旋转", Font,
                    new Point((int)Math.Clamp(box.Left, 0, Math.Max(0, Width - 200)), (int)Math.Clamp(box.Top - Font.Height - 5, 0, Math.Max(0, Height - Font.Height))),
                    valid ? Color.LightGreen : Color.Salmon, Color.FromArgb(29, 34, 37));
            }
            else if (CanUseGridBrush)
            {
                var tint = Color.FromArgb(65, MP_StudioTheme.Text);
                if (MirrorMode != SurfaceMirrorMode.Off || IsWallBrush)
                {
                    int size = Tool is CanvasTool.Place or CanvasTool.Line ? SurfaceBrushSize : 1;
                    var tip = surfaceMirror.Expand(SurfaceStroke.Build(CanvasTool.Place, p, p, size, RoundSurfaceBrush));
                    DrawGridStrokeCells(g, tip, e.ClipRectangle, tint);
                }
                else
                {
                    using var brushPreview = new SolidBrush(tint);
                    if (Tool is CanvasTool.Place or CanvasTool.Line)
                        foreach (Rectangle row in SurfaceStroke.TipRows(p, SurfaceBrushSize, RoundSurfaceBrush))
                            g.FillRectangle(brushPreview, ScreenRect(row));
                    else g.FillRectangle(brushPreview, ScreenRect(new(p.X, p.Y, 1, 1)));
                }
            }
            else if (Tool == CanvasTool.Place && Brush != null && VisibleLayers.Contains(Brush.Kind))
            {
                var placements = MirrorPlacements([CreateBrushPlacement(p)], out bool compatible);
                bool valid = compatible && index.CanPlace(placements, replaceSameBuildings: true);
                using SolidBrush tint = new(Color.FromArgb(55, valid ? Color.LightGreen : Color.IndianRed));
                foreach (var ghost in placements)
                {
                    var r = ScreenRect(StructureDocument.Footprint(ghost, Catalog));
                    if (r.IntersectsWith(e.ClipRectangle)) g.FillRectangle(tint, r);
                    if (VisualScreenBounds(ghost).IntersectsWith(e.ClipRectangle)) DrawItem(g, ghost, .45f);
                    if (ShowTurretExplosionRanges) DrawTurretExplosionRange(g, ghost, e.ClipRectangle, preview: true);
                    if (ShowTurretFiringRanges) DrawTurretFiringRange(g, ghost, e.ClipRectangle, preview: true);
                    if (ShowProximityRanges) DrawProximityRange(g, ghost, e.ClipRectangle, preview: true);
                    if (ShowShieldRanges) DrawShieldRange(g, ghost, e.ClipRectangle, preview: true);
                }
            }
        }
    }
    private void DrawCanvasBase(Graphics g, Rectangle viewport, bool grid)
    {
        DrawScene(g, viewport, drawSolids: false);
        if (grid)
        {
            using Pen minor = new(Color.FromArgb(32, MP_StudioTheme.Text));
            int minX = (int)Math.Floor((viewport.Left - origin.X) / cellSize) - 1;
            int maxX = (int)Math.Ceiling((viewport.Right - origin.X) / cellSize) + 1;
            int minZ = (int)Math.Floor((origin.Y - viewport.Bottom) / cellSize) - 1;
            int maxZ = (int)Math.Ceiling((origin.Y - viewport.Top) / cellSize) + 1;
            for (int x = minX; x <= maxX; x++) { float sx = Screen(x + .5f, 0).X; g.DrawLine(minor, sx, viewport.Top, sx, viewport.Bottom); }
            for (int z = minZ; z <= maxZ; z++) { float sy = Screen(0, z + .5f).Y; g.DrawLine(minor, viewport.Left, sy, viewport.Right, sy); }
            using Pen axis = new(Color.FromArgb(70, MP_StudioTheme.Text));
            g.DrawLine(axis, origin.X, viewport.Top, origin.X, viewport.Bottom);
            g.DrawLine(axis, viewport.Left, origin.Y, viewport.Right, origin.Y);
        }
        DrawSolids(g, viewport);
        if (ShowVacuumPreview) DrawVacuumPreview(g, viewport);
        if (!VisibleLayers.Contains("Building")) return;
        if (ShowTurretExplosionRanges)
            foreach (var item in solids)
                if (!removals.Contains(item)) DrawTurretExplosionRange(g, item, viewport);
        if (ShowTurretFiringRanges)
            foreach (var item in solids)
                if (!removals.Contains(item)) DrawTurretFiringRange(g, item, viewport);
        if (ShowProximityRanges)
            foreach (var item in solids)
                if (!removals.Contains(item)) DrawProximityRange(g, item, viewport);
        if (ShowShieldRanges)
            foreach (var item in solids)
                if (!removals.Contains(item)) DrawShieldRange(g, item, viewport);
    }

    private void DrawTurretExplosionRange(Graphics g, PlacedItem item, RectangleF viewport, bool preview = false)
    {
        if (item.Kind != "Building") return;
        float radius = Catalog.Find(item.Kind, item.DefName)?.TurretExplosionRadius ?? 0;
        if (!float.IsFinite(radius) || radius <= 0) return;
        // CompExplosive detonates at Thing.Position, including even-sized buildings.
        PointF center = Screen(item.X, item.Z);
        float pixels = radius * cellSize;
        RectangleF area = new(center.X - pixels, center.Y - pixels, pixels * 2, pixels * 2);
        if (!area.IntersectsWith(viewport)) return;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color color = preview ? Color.FromArgb(255, 210, 110) : Color.FromArgb(255, 143, 92);
        using SolidBrush fill = new(Color.FromArgb(preview ? 26 : 18, color));
        using Pen edge = new(Color.FromArgb(210, color), 1.5f) { DashStyle = preview ? DashStyle.Dash : DashStyle.Solid };
        g.FillEllipse(fill, area); g.DrawEllipse(edge, area);
        g.DrawLine(edge, center.X - 4, center.Y, center.X + 4, center.Y);
        g.DrawLine(edge, center.X, center.Y - 4, center.X, center.Y + 4);
        g.Restore(state);
        if (cellSize >= 12 && viewport.Contains(center))
            TextRenderer.DrawText(g, $"损毁爆炸 R {radius:0.##} 格", Font,
                Point.Round(new(center.X + 8, center.Y + 8)), color, Color.FromArgb(29, 34, 37),
                TextFormatFlags.PreserveGraphicsClipping);
    }
    private void DrawProximityRange(Graphics g, PlacedItem item, RectangleF viewport, bool preview = false)
    {
        if (item.Kind != "Building") return;
        CatalogItem entry = Catalog.Find(item.Kind, item.DefName);
        if (entry == null) return;
        PointF center = Screen(item.X, item.Z);
        var ranges = new (float Radius, Color Color, string Label)[]
        {
            (entry.ProximityTriggerRadius ?? 0, Color.FromArgb(81, 202, 218), "探测"),
            (entry.DormantWakeRadius ?? 0, Color.FromArgb(239, 171, 90), "唤醒")
        };
        foreach (var range in ranges)
        {
            if (!float.IsFinite(range.Radius) || range.Radius <= 0) continue;
            float pixels = range.Radius * cellSize;
            RectangleF area = new(center.X - pixels, center.Y - pixels, pixels * 2, pixels * 2);
            if (!area.IntersectsWith(viewport)) continue;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            const int alpha = 170;
            using SolidBrush fill = new(Color.FromArgb(preview ? 12 : 9, range.Color));
            using Pen edge = new(Color.FromArgb(alpha, range.Color), 1.6f)
            {
                DashStyle = preview ? DashStyle.Dash : DashStyle.Solid
            };
            g.FillEllipse(fill, area);
            g.DrawEllipse(edge, area);
            g.Restore(state);
            if (cellSize >= 14 && viewport.Contains(center))
                TextRenderer.DrawText(g, $"{range.Label} R {range.Radius:0.##} 格", Font,
                    new Point((int)center.X + 8, (int)center.Y + (range.Label == "探测" ? 11 : 29)),
                    range.Color, Color.FromArgb(29, 34, 37), TextFormatFlags.PreserveGraphicsClipping);
        }
    }
    private void DrawShieldRange(Graphics g, PlacedItem item, RectangleF viewport, bool preview = false)
    {
        if (item.Kind != "Building") return;
        CatalogItem entry = Catalog.Find(item.Kind, item.DefName);
        if (entry?.ShieldRadii == null || entry.ShieldRadii.Count == 0) return;
        PointF center = Screen(item.X, item.Z);
        Color ringColor = Color.FromArgb(133, 182, 245);
        const int pulse = 165;
        foreach (float radius in entry.ShieldRadii)
        {
            if (!float.IsFinite(radius) || radius <= 0) continue;
            float pixels = radius * cellSize;
            RectangleF area = new(center.X - pixels, center.Y - pixels, pixels * 2, pixels * 2);
            if (!area.IntersectsWith(viewport)) continue;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using SolidBrush tint = new(Color.FromArgb(preview ? 14 : 8, ringColor));
            using Pen ring = new(Color.FromArgb(pulse, ringColor), 1.8f)
            {
                DashStyle = preview ? DashStyle.Dash : DashStyle.Solid
            };
            g.FillEllipse(tint, area);
            g.DrawEllipse(ring, area);
            g.Restore(state);
            if (cellSize >= 13 && viewport.Contains(center))
                TextRenderer.DrawText(g, $"护盾 R {radius:0.##} 格", Font,
                    new Point((int)center.X + 8, (int)center.Y + 47),
                    ringColor, Color.FromArgb(29, 34, 37), TextFormatFlags.PreserveGraphicsClipping);
        }
    }
    private void DrawScene(Graphics g, RectangleF viewport, bool drawSolids = true)
    {
        if (VisibleLayers.Contains("Terrain"))
        {
            int quality = cellSize <= 4 ? 4 : cellSize <= 8 ? 8 : cellSize <= 16 ? 16 : 32;
            int edgeDensity = Math.Max(16, quality);
            Point a = Grid(Point.Round(new(viewport.Left, viewport.Bottom))), b = Grid(Point.Round(new(viewport.Right, viewport.Top)));
            Point min = StructureIndex.Chunk(new(a.X - 1, a.Y - 1)), max = StructureIndex.Chunk(new(b.X + 1, b.Y + 1));
            if (ShowPlatformEdges)
                DrawPlatformEdges(g, viewport, min, StructureIndex.Chunk(new(b.X + 1, b.Y + 2)), edgeDensity, faces: true);
            for (int z = min.Y; z <= max.Y; z++) for (int x = min.X; x <= max.X; x++)
            {
                Point chunk = new(x, z); if (!index.TerrainChunks.ContainsKey(chunk)) continue;
                var dest = ScreenRect(new(x * StructureIndex.ChunkSize, z * StructureIndex.ChunkSize, StructureIndex.ChunkSize, StructureIndex.ChunkSize));
                if (!dest.IntersectsWith(viewport)) continue;
                DrawTerrainRaster(g, TerrainChunk(chunk, quality), dest, viewport);
            }
            if (ShowPlatformEdges) DrawPlatformEdges(g, viewport, min, max, edgeDensity, faces: false);
        }
        if (drawSolids)
        {
            DrawSolids(g, viewport);
            if (ShowVacuumPreview) DrawVacuumPreview(g, viewport);
            if (ShowShieldRanges && VisibleLayers.Contains("Building"))
                foreach (var item in solids)
                    if (!removals.Contains(item)) DrawShieldRange(g, item, viewport);
        }
    }
    private void DrawSolids(Graphics g, RectangleF viewport)
    {
        if (solidDirty)
        {
            solids = Document.Items.Where(i => !StructureDocument.IsSurface(i.Kind) && !removals.Contains(i))
                .OrderBy(StructureDocument.DrawOrder).ThenByDescending(i => i.Z).ToList();
            solidDirty = false;
        }
        bool roofDrawn = false;
        foreach (var item in solids)
        {
            if (!roofDrawn && item.Kind == "Marker") { DrawRoofOverlay(g, viewport); roofDrawn = true; }
            if (!VisibleLayers.Contains(item.Kind) || removals.Contains(item)) continue;
            var entry = Catalog.Find(item.Kind, item.DefName);
            var box = VisualScreenBounds(VisualBounds(item, entry));
            float margin = item.Kind == "Marker" ? cellSize : 2;
            box.Inflate(margin, margin);
            if (box.IntersectsWith(viewport))
            {
                DrawItem(g, item);
                if (cellSize >= 12 && entry?.CanBeDormant == true && (item.StartDormant ?? Document.StartDormant))
                {
                    var badge = ScreenRect(StructureDocument.Footprint(item, Catalog));
                    TextRenderer.DrawText(g, "Z", Font, Point.Round(new(badge.Right - 13, badge.Top)), Color.LightSkyBlue,
                        Color.FromArgb(42, 48, 51), TextFormatFlags.PreserveGraphicsClipping);
                }
            }
        }
        if (!roofDrawn) DrawRoofOverlay(g, viewport);
    }
    private void DrawItem(Graphics g, PlacedItem item, float alpha = 1, StructureIndex linkedIndex = null,
        HashSet<(string Path, int Rotation)> waiting = null)
    {
        linkedIndex ??= index;
        CatalogItem entry = Catalog.Find(item.Kind, item.DefName);
        Rectangle rect = StructureDocument.Footprint(item, Catalog);
        PointF center = Screen(rect.Left + (rect.Width - 1) / 2f, rect.Top + (rect.Height - 1) / 2f);
        if (item.Kind == "Roof") { DrawRoof(g, ScreenRect(rect), alpha); return; }
        if (item.Kind == "Marker") { DrawMarker(g, item, center, alpha, linkedIndex); return; }
        if (entry == null)
        {
            DrawMissingTexture(g, ScreenRect(rect), cellSize);
            return;
        }
        string texturePath = Catalog.TextureFor(entry, item.Stuff);
        Color color = item.Stuff == null ? entry.Color : Catalog.MaterialColor(item.Stuff, entry.Color);
        var texture = SceneTexture(texturePath, item.Rotation, waiting);
        if (texture?.Draw(bitmap => DrawItemSprite(g, item, linkedIndex, entry, texturePath, bitmap, center, color, alpha)) != true)
        {
            DrawTexturePlaceholder(g, ScreenRect(rect), color, alpha);
            return;
        }
        if (!string.IsNullOrEmpty(entry.TopTexture) && entry.TopSize > 0)
        {
            // Finish reading the body texture before acquiring the turret top.
            SceneTexture(entry.TopTexture, waiting: waiting)?.Draw(top =>
            {
                GraphicsState state = g.Save();
                g.TranslateTransform(center.X, center.Y);
                g.RotateTransform(item.Rotation * 90);
                float size = entry.TopSize * cellSize;
                DrawTinted(g, top, new(-size / 2, -size / 2, size, size), new(0, 0, top.Width, top.Height), Color.White, alpha);
                g.Restore(state);
            });
        }
    }

    private static void DrawMissingTexture(Graphics g, RectangleF bounds, float size)
    {
        using Pen outline = new(Color.FromArgb(216, 117, 105), Math.Max(1f, size / 12f));
        using SolidBrush tint = new(Color.FromArgb(90, 139, 68, 64));
        g.FillRectangle(tint, bounds);
        g.DrawRectangle(outline, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        if (bounds.Width > 9 && bounds.Height > 9)
        {
            g.DrawLine(outline, bounds.Left + 3, bounds.Top + 3, bounds.Right - 3, bounds.Bottom - 3);
            g.DrawLine(outline, bounds.Right - 3, bounds.Top + 3, bounds.Left + 3, bounds.Bottom - 3);
        }
    }

    private static void DrawTexturePlaceholder(Graphics g, RectangleF bounds, Color color, float alpha)
    {
        using SolidBrush fill = new(Color.FromArgb(Math.Clamp((int)(alpha * 62), 0, 255), color));
        using Pen outline = new(Color.FromArgb(Math.Clamp((int)(alpha * 150), 0, 255), 24, 34, 39), 1);
        g.FillRectangle(fill, bounds);
        if (bounds.Width >= 3 && bounds.Height >= 3)
            g.DrawRectangle(outline, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    private void DrawItemSprite(Graphics g, PlacedItem item, StructureIndex linkedIndex, CatalogItem entry,
        string texturePath, Bitmap texture, PointF center, Color color, float alpha)
    {
        Rectangle source = new(0, 0, texture.Width, texture.Height);
        if (entry.Linked || LinkedGraphics.IsSeamJoinable(entry))
        {
            var cells = item.Kind == "Terrain" ? linkedIndex.Terrain : linkedIndex.Solid;
            int neighbors = LinkedGraphics.Mask(item, Catalog, cells);
            source = LinkedGraphics.GraphicSource(entry, texture, texturePath, neighbors);
        }
        float w = item.Kind == "Terrain" ? 1 : entry.DrawX, h = item.Kind == "Terrain" ? 1 : entry.DrawZ;
        float x = center.X + entry.OffsetX * cellSize, y = center.Y - entry.OffsetZ * cellSize;
        float width = w * cellSize, height = h * cellSize;
        bool rotate = item.Rotation != 0 && entry.GraphicClass != "Graphic_Multi" && entry.Rotatable && !entry.Linked;
        RectangleF bounds = new(x - width / 2, y - height / 2, width, height);
        if (rotate || cellSize > 24 || alpha != 1 || !DrawOverviewSprite(g, texture, source, bounds, color))
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(x, y);
            if (rotate) g.RotateTransform(item.Rotation * 90);
            DrawTinted(g, texture, new(-width / 2, -height / 2, width, height), source, color, alpha);
            g.Restore(state);
        }
        if (entry.Linked && entry.LinkType == "CornerFiller")
        {
            // Native Graphic_LinkedCornerFiller covers only fully surrounded corners.
            int corners = LinkedGraphics.CornerMask(item, Catalog, linkedIndex.Solid), bit = 1;
            Color sample = texture.GetPixel(source.X + source.Width / 2, source.Y + (int)(source.Height * .4f));
            using SolidBrush fill = new(Color.FromArgb((int)(sample.A * alpha), sample.R * color.R / 255, sample.G * color.G / 255, sample.B * color.B / 255));
            foreach (var (dx, dz) in new[] { (-1, -1), (-1, 1), (1, 1), (1, -1) })
            {
                if ((corners & bit) != 0)
                    g.FillRectangle(fill, center.X + (dx * .25f - .25f) * cellSize, center.Y - (dz * .25f + .09f + .25f) * cellSize, .5f * cellSize, .5f * cellSize);
                bit <<= 1;
            }
        }
    }
    public static void DrawTinted(Graphics g, Bitmap image, RectangleF dest, Rectangle source, Color color, float alpha)
    {
        if (color.ToArgb() == Color.White.ToArgb() && alpha == 1) { g.DrawImage(image, dest, source, GraphicsUnit.Pixel); return; }
        using ImageAttributes attr = new();
        attr.SetColorMatrix(new ColorMatrix(new[] { new[] { color.R / 255f, 0f, 0f, 0f, 0f }, new[] { 0f, color.G / 255f, 0f, 0f, 0f }, new[] { 0f, 0f, color.B / 255f, 0f, 0f }, new[] { 0f, 0f, 0f, alpha, 0f }, new[] { 0f, 0f, 0f, 0f, 1f } }));
        g.DrawImage(image, Rectangle.Round(dest), source.X, source.Y, source.Width, source.Height, GraphicsUnit.Pixel, attr);
    }
    public Bitmap ExportPreview(int maxDimension = 2048)
    {
        if (Document.Items.Count == 0) throw new InvalidOperationException("结构为空。");
        Rectangle bounds = BoundsFor(Document.Items); bounds.Inflate(3, 3);
        if (bounds.Width > 512 || bounds.Height > 512) throw new InvalidOperationException("结构范围超过 512 格，无法导出整张预览；请缩小结构范围。");
        int size = Math.Clamp(maxDimension / Math.Max(bounds.Width, bounds.Height), 2, 64);
        Bitmap output = new(bounds.Width * size, bounds.Height * size);
        using Graphics g = Graphics.FromImage(output); g.Clear(Color.FromArgb(42, 48, 51)); g.InterpolationMode = InterpolationMode.Bilinear;
        float savedSize = cellSize; PointF savedOrigin = origin;
        try { exportingPreview = true; ClearTerrainCache(); cellSize = size; origin = new((-bounds.Left + .5f) * size, (bounds.Bottom - .5f) * size); DrawScene(g, new(0, 0, output.Width, output.Height)); }
        finally { exportingPreview = false; cellSize = savedSize; origin = savedOrigin; ClearTerrainCache(); }
        return output;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            zoomSettleTimer?.Dispose();
            ClearCameraPreviews(); ClearTerrainCache(); ClearPastePreview(); ClearOverviewSprites();
        }
        base.Dispose(disposing);
    }
}
