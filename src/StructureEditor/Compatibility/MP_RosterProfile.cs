using System.Xml.Linq;

namespace StructureEditor.Compatibility;

internal sealed class MP_RosterOverrides
{
    internal sealed record Entry(string Package, Dictionary<string, string> Values);

    internal Dictionary<(string Scope, string Unit), Entry> Entries { get; } = new();

    internal string Get(string scope, string unit, string key, string fallback = null)
        => Entries.TryGetValue((scope, unit), out var row) ? row.Values.GetValueOrDefault(key, fallback) : fallback;

    internal void Set(string scope, string unit, string key, string value, string package = null)
    {
        Entries.TryGetValue((scope, unit), out var row);
        if (value == null)
        {
            if (row != null && row.Values.Remove(key) && row.Values.Count == 0) Entries.Remove((scope, unit));
            return;
        }
        row ??= new Entry(package, new(StringComparer.Ordinal));
        if (!string.IsNullOrEmpty(package) && row.Package != package) row = row with { Package = package };
        row.Values[key] = value;
        Entries[(scope, unit)] = row;
    }

    internal MP_RosterOverrides Copy()
    {
        var result = new MP_RosterOverrides();
        foreach (var (key, row) in Entries) result.Entries.Add(key, new(row.Package, new(row.Values, StringComparer.Ordinal)));
        return result;
    }

    internal bool SameAs(MP_RosterOverrides other)
        => Entries.Count == other.Entries.Count && Entries.All(pair =>
            other.Entries.TryGetValue(pair.Key, out var row) && row.Package == pair.Value.Package &&
            row.Values.Count == pair.Value.Values.Count && pair.Value.Values.All(field => row.Values.GetValueOrDefault(field.Key) == field.Value));
}

internal sealed class MP_RosterProfile(string directory, string modFolder)
{
    internal string FilePath { get; } = Path.Combine(directory, "MP_UnitRosters.xml");

    internal MP_RosterOverrides Load()
    {
        if (File.Exists(FilePath)) return Parse(MP_ProfileXml.Read(FilePath));
        var result = new MP_RosterOverrides();
        XElement legacy = MP_ProfileXml.ReadLegacy(directory, modFolder)?.Element("MP_UnitRosters");
        if (legacy == null) return result;
        if (legacy.Element("version") is XElement version && version.Value != "1")
            throw new InvalidDataException("无法识别旧编组配置版本。");
        foreach (XElement node in legacy.Element("overrides")?.Elements("li") ?? Enumerable.Empty<XElement>())
        {
            string scope = (string)node.Element("scope"), unit = Canonical(scope, (string)node.Element("unit"));
            if (string.IsNullOrWhiteSpace(scope) || string.IsNullOrWhiteSpace(unit)) continue;
            var values = node.Element("values");
            if (values?.HasElements != true) continue;
            var keys = values.Element("keys")?.Elements("li").ToArray();
            var data = values.Element("values")?.Elements("li").ToArray();
            if (keys == null || data == null || keys.Length != data.Length)
                throw new InvalidDataException("旧编组配置的字段和值数量不一致。");
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < keys.Length; i++)
                if (string.IsNullOrWhiteSpace(keys[i].Value) || !fields.TryAdd(keys[i].Value, data[i].Value))
                    throw new InvalidDataException("旧编组配置含有无效或重复的字段。");
            if (fields.Count != 0) result.Entries.TryAdd((scope, unit), new(Package((string)node.Element("package")), fields));
        }
        return result;
    }

    internal void Save(MP_RosterOverrides draft, MP_RosterOverrides baseline)
    {
        MP_ProfileXml.Write(FilePath, () =>
        {
            if (!Load().SameAs(baseline))
                throw new IOException("编组配置已在其他窗口修改。可用「放弃更改」重新读取。");
            return Serialize(draft);
        });
    }

    internal static XElement Serialize(MP_RosterOverrides data)
        => new("UnitRosters", new XAttribute("version", "1"),
            data.Entries.OrderBy(pair => pair.Key.Scope, StringComparer.Ordinal).ThenBy(pair => pair.Key.Unit, StringComparer.Ordinal)
                .Select(pair => new XElement("override", new XAttribute("scope", pair.Key.Scope),
                    new XAttribute("unit", pair.Key.Unit), string.IsNullOrEmpty(pair.Value.Package) ? null : new XAttribute("package", pair.Value.Package),
                    pair.Value.Values.OrderBy(field => field.Key, StringComparer.Ordinal)
                        .Select(field => new XElement("value", new XAttribute("key", field.Key), field.Value)))));

    internal static MP_RosterOverrides Parse(XElement root)
    {
        if (root?.Name != "UnitRosters" || (string)root.Attribute("version") != "1")
            throw new InvalidDataException("无法识别袭击编组配置格式。");
        var result = new MP_RosterOverrides();
        var seen = new HashSet<(string, string)>();
        foreach (XElement node in root.Elements())
        {
            string scope = (string)node.Attribute("scope"), unit = Canonical(scope, (string)node.Attribute("unit"));
            if (node.Name != "override" || string.IsNullOrWhiteSpace(scope) || string.IsNullOrWhiteSpace(unit) || !seen.Add((scope, unit)))
                throw new InvalidDataException("袭击编组配置含有无效或重复的记录。");
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (XElement field in node.Elements())
            {
                string key = (string)field.Attribute("key");
                if (field.Name != "value" || field.HasElements || string.IsNullOrWhiteSpace(key) || !fields.TryAdd(key, field.Value))
                    throw new InvalidDataException("袭击编组配置含有无效或重复的字段。");
            }
            if (fields.Count > 0) result.Entries.Add((scope, unit), new(Package((string)node.Attribute("package")), fields));
        }
        return result;
    }

    private static string Package(string package) => string.IsNullOrWhiteSpace(package) ? null : package;

    private static string Canonical(string scope, string id)
    {
        if (scope == "Compatibility") return "Global".Equals(id, StringComparison.OrdinalIgnoreCase) ? "Global" : id?.ToLowerInvariant();
        return id == "MP_FleshScyther" ? "MP_FleshMilitor" : id;
    }
}
