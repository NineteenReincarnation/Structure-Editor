using System.Text.Json;
using System.Xml;

namespace StructureEditor;

// Structure library listings need only DefName/Label, not full placed-item data.
// Cache each file's small header until its size or modification time changes.
internal sealed class MP_StructureHeaderIndex
{
    private sealed record Entry(long Length, DateTime ModifiedUtc,
        IReadOnlyList<(string Id, string Label)> Headers);
    private readonly Dictionary<string, Entry> entries =
        new(StringComparer.OrdinalIgnoreCase);

    internal int ParseCount { get; private set; }

    internal IReadOnlyList<(string Id, string Label)> Read(string path)
    {
        FileInfo file = new(path);
        if (!file.Exists) return Array.Empty<(string Id, string Label)>();
        if (entries.TryGetValue(file.FullName, out Entry cached)
            && cached.Length == file.Length
            && cached.ModifiedUtc == file.LastWriteTimeUtc)
            return cached.Headers;

        // An incomplete XML/JSON file must not be cached: a later refresh
        // retries it after the editor or another program finishes saving.
        IReadOnlyList<(string Id, string Label)> headers = Parse(file.FullName);
        ParseCount++;
        entries[file.FullName] = new Entry(file.Length, file.LastWriteTimeUtc, headers);
        return headers;
    }

    internal void Prune(IEnumerable<string> activeFiles)
    {
        HashSet<string> live = new(activeFiles, StringComparer.OrdinalIgnoreCase);
        foreach (string path in entries.Keys.Where(path => !live.Contains(path)).ToArray())
            entries.Remove(path);
    }

    private static IReadOnlyList<(string Id, string Label)> Parse(string file)
    {
        if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            // Most saved projects are UTF-8. Retain File.ReadAllText's
            // BOM-aware behavior for legacy UTF-16/UTF-32 JSON documents.
            using FileStream input = File.OpenRead(file);
            Span<byte> header = stackalloc byte[4];
            int count = input.Read(header);
            input.Position = 0;
            bool unicode = count >= 2 &&
                ((header[0] == 0xFF && header[1] == 0xFE)
                || (header[0] == 0xFE && header[1] == 0xFF)
                || (count >= 4 && header[0] == 0 && header[1] == 0
                    && header[2] == 0xFE && header[3] == 0xFF));
            using JsonDocument json = unicode
                ? JsonDocument.Parse(File.ReadAllText(file))
                : JsonDocument.Parse(input);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("DefName", out JsonElement idElement)
                || !json.RootElement.TryGetProperty("Items", out _)
                || idElement.ValueKind != JsonValueKind.String)
                return Array.Empty<(string Id, string Label)>();
            string id = idElement.GetString();
            if (string.IsNullOrWhiteSpace(id))
                return Array.Empty<(string Id, string Label)>();
            string label = json.RootElement.TryGetProperty("Label", out JsonElement labelElement)
                && labelElement.ValueKind == JsonValueKind.String
                ? labelElement.GetString() : null;
            return [(id, string.IsNullOrWhiteSpace(label) ? id : label)];
        }
        using XmlReader reader = XmlReader.Create(file, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true
        });
        reader.MoveToContent();
        int definitionDepth = reader.LocalName == "Defs" ? 1 : 0;
        var headers = new List<(string Id, string Label)>();
        while (!reader.EOF)
        {
            if (reader.NodeType != XmlNodeType.Element || reader.Depth != definitionDepth)
            { reader.Read(); continue; }
            if (reader.LocalName is not ("MechProtocol.MP_StructureDef" or "StructureFramework.StructureDef"
                or "StructureEditor.StructureDef" or "PrefabDef") ||
                string.Equals(reader.GetAttribute("Abstract"), "true", StringComparison.OrdinalIgnoreCase))
            { reader.Skip(); continue; }
            string id = null, label = null;
            using (XmlReader definition = reader.ReadSubtree())
            {
                definition.Read();
                definition.Read();
                while (!definition.EOF)
                {
                    if (definition.NodeType != XmlNodeType.Element || definition.Depth != 1)
                    { definition.Read(); continue; }
                    if (definition.LocalName == "defName" && id == null) id = definition.ReadElementContentAsString();
                    else if (definition.LocalName == "label" && label == null) label = definition.ReadElementContentAsString();
                    else definition.Skip();
                }
            }
            if (!string.IsNullOrWhiteSpace(id)) headers.Add((id, label ?? id));
            reader.Read();
        }
        return headers;
    }
}
