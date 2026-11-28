namespace StructureEditor;

public partial class StructureCanvas
{
    private PlacedItem ReflectItem(PlacedItem item, SurfaceMirrorMode reflection, out bool fits)
    {
        var copy = item.Copy();
        if (item.Kind == "Pawn" || item.Kind == "Building" && Catalog.Find(item.Kind, item.DefName)?.Rotatable != false)
            copy.Rotation = SurfaceMirror.ReflectRotation(item.Rotation, reflection);

        Rectangle target = surfaceMirror.Reflect(StructureDocument.Footprint(item, Catalog), reflection);
        copy.X = copy.Z = 0;
        Rectangle offset = StructureDocument.Footprint(copy, Catalog);
        fits = target.Size == offset.Size;
        copy.X = target.X - offset.X;
        copy.Z = target.Y - offset.Y;
        return copy;
    }

    private List<PlacedItem> MirrorPlacements(List<PlacedItem> source, out bool compatible)
    {
        compatible = true;
        if (MirrorMode == SurfaceMirrorMode.Off) return source;
        var result = new List<PlacedItem>(source);
        var footprints = source.Where(item => item.Kind != "Marker")
            .ToLookup(item => (item.Kind, StructureDocument.Footprint(item, Catalog)))
            .ToDictionary(group => group.Key, group => group.ToList());
        var markers = source.Where(item => item.Kind == "Marker" && !string.IsNullOrWhiteSpace(item.DefName))
            .ToLookup(item => item.DefName, StringComparer.OrdinalIgnoreCase);
        var markerCopies = new HashSet<(string Name, Point Cell, Point? Partner)>();
        Point? PartnerCell(PlacedItem marker)
        {
            string name = MarkerBase(marker.DefName);
            var partner = markers[IsFacingMarker(marker.DefName) ? name : name + ".Facing"].FirstOrDefault();
            return partner == null ? null : new Point(partner.X, partner.Z);
        }
        foreach (var marker in markers.SelectMany(group => group))
            markerCopies.Add((marker.DefName, new(marker.X, marker.Z), PartnerCell(marker)));
        foreach (SurfaceMirrorMode reflection in surfaceMirror.Reflections())
            foreach (var item in source)
            {
                var copy = ReflectItem(item, reflection, out bool fits);
                compatible &= fits;
                if (item.Kind == "Marker")
                {
                    if (string.IsNullOrWhiteSpace(item.DefName)) continue;
                    Point? partner = PartnerCell(item);
                    if (partner.HasValue) partner = surfaceMirror.Reflect(partner.Value, reflection);
                    if (!markerCopies.Add((item.DefName, new(copy.X, copy.Z), partner))) continue;
                    copy.DefName = MarkerBase(item.DefName) + MirrorMarkerSuffixes[(int)reflection] +
                        (IsFacingMarker(item.DefName) ? ".Facing" : "");
                }
                else
                {
                    var key = (copy.Kind, StructureDocument.Footprint(copy, Catalog));
                    if (!footprints.TryGetValue(key, out var matching))
                        footprints.Add(key, matching = new List<PlacedItem>());
                    // A mirror that lands on the exact same footprint shares the original object.
                    if (matching.Any(placed => placed.DefName == copy.DefName && placed.Stuff == copy.Stuff &&
                        placed.StartDormant == copy.StartDormant && placed.Modifiers.SequenceEqual(copy.Modifiers))) continue;
                    matching.Add(copy);
                }
                result.Add(copy);
            }
        return result;
    }

    private static bool IsFacingMarker(string name) => name.EndsWith(".Facing", StringComparison.OrdinalIgnoreCase);
    private static string MarkerBase(string name) => IsFacingMarker(name) ? name[..^7] : name;
    private static readonly string[] MirrorMarkerSuffixes =
        ["", ".MirrorX", ".MirrorZ", ".MirrorXZ", ".MirrorDiagonal", ".Rotate270", ".Rotate90", ".MirrorAntiDiagonal"];

    private static string MarkerFamily(string name)
    {
        string root = MarkerBase(name);
        for (int i = 1; i < MirrorMarkerSuffixes.Length; i++)
        {
            string suffix = MirrorMarkerSuffixes[i];
            if (root.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return root[..^suffix.Length];
        }
        return root;
    }

    private IEnumerable<PlacedItem> MirrorDeletionTargets(PlacedItem original)
    {
        yield return original;
        if (MirrorMode == SurfaceMirrorMode.Off ||
            original.Kind == "Marker" && string.IsNullOrWhiteSpace(original.DefName)) yield break;
        Rectangle footprint = StructureDocument.Footprint(original, Catalog);
        foreach (SurfaceMirrorMode reflection in surfaceMirror.Reflections())
        {
            Rectangle target = surfaceMirror.Reflect(footprint, reflection);
            if (original.Kind == "Marker")
            {
                foreach (var marker in index.Markers.Values)
                    if (marker.X == target.X && marker.Z == target.Y &&
                        IsFacingMarker(marker.DefName) == IsFacingMarker(original.DefName) &&
                        string.Equals(MarkerFamily(marker.DefName), MarkerFamily(original.DefName), StringComparison.OrdinalIgnoreCase))
                        yield return marker;
                continue;
            }
            var candidate = index.Hit(target.Location, original.Kind);
            if (candidate != null && candidate.Kind == original.Kind &&
                (StructureDocument.IsSurface(original.Kind) || candidate.DefName == original.DefName) &&
                StructureDocument.Footprint(candidate, Catalog) == target)
                yield return candidate;
        }
    }

    private PlacedItem EraseSource(Point cell)
    {
        bool respectLayer = !erasing || EditLayer is "Roof" or "Marker";
        var hit = At(cell, respectLayer);
        if (hit != null || MirrorMode == SurfaceMirrorMode.Off) return hit;
        foreach (SurfaceMirrorMode reflection in surfaceMirror.Reflections())
        {
            Point reflected = surfaceMirror.Reflect(cell, reflection);
            if (visited.Contains(reflected)) continue;
            hit = At(reflected, respectLayer);
            if (hit != null) return hit;
        }
        return null;
    }

    private void EraseAt(Point cell)
    {
        var hit = EraseSource(cell);
        if (hit == null) return;
        if (MirrorMode == SurfaceMirrorMode.Off) { RemoveItem(hit); return; }
        var targets = MirrorDeletionTargets(hit).Distinct().ToArray();
        foreach (var target in targets)
        {
            foreach (Point covered in StructureDocument.Footprint(target, Catalog).GetCells()) visited.Add(covered);
            RemoveItem(target);
        }
    }
}
