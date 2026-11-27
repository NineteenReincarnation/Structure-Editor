namespace StructureEditor.Compatibility;

internal static class MP_LayoutLocations
{
    internal static string Library(Catalog catalog)
    {
        string root = catalog?.Sources.FirstOrDefault(source =>
            string.Equals(source.PackageId, "anno.mechprotocol", StringComparison.OrdinalIgnoreCase))?.Root;
        return root == null ? null : Path.Combine(root, "1.7", "StructureLayouts");
    }

    internal static bool IsNativeDef(string file, string layoutLibrary)
    {
        if (file == null || layoutLibrary == null) return false;
        string version = Path.GetDirectoryName(layoutLibrary)!;
        string mod = Path.GetDirectoryName(version)!;
        string full = Path.GetFullPath(file);
        return new[] { version, mod }.Any(root =>
            full.StartsWith(Path.Combine(root, "Defs") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsLayout(string file, string layoutLibrary) =>
        file != null && layoutLibrary != null &&
        Path.GetFullPath(file).StartsWith(layoutLibrary + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal static string FindMovedLayout(Catalog catalog, string previousPath, string id)
    {
        if (string.IsNullOrWhiteSpace(previousPath) || string.IsNullOrWhiteSpace(id) ||
            !id.StartsWith("MP_", StringComparison.Ordinal) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return null;
        string name = Path.GetFileName(previousPath);
        if (!name.Equals(id + ".xml", StringComparison.OrdinalIgnoreCase) &&
            !name.Equals(id + ".structure.json", StringComparison.OrdinalIgnoreCase)) return null;
        string library = Library(catalog);
        if (!Directory.Exists(library)) return null;
        try
        {
            var matches = Directory.EnumerateFiles(library, id + ".xml", SearchOption.AllDirectories).Take(2).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
