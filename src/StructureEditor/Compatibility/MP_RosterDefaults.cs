using System.Globalization;
using System.Xml.Linq;

namespace StructureEditor.Compatibility;

internal enum MP_RosterSection { Ordinary, Main, Cocoon, Compatibility }

internal sealed record MP_RosterGroup(MP_RosterSection Section, string Id, string Label,
    Dictionary<string, string> Settings, Dictionary<string, Dictionary<string, string>> Entries, bool Pincer = false,
    HashSet<string> Allowed = null, HashSet<string> Denied = null)
{
    internal string Scope => Section switch
    {
        MP_RosterSection.Ordinary => "Ordinary:" + Id,
        MP_RosterSection.Main => "Main:" + Id,
        MP_RosterSection.Cocoon => "Cocoon",
        _ => "Compatibility"
    };

    internal string SettingsScope => Section switch
    {
        MP_RosterSection.Ordinary => "Strategy",
        MP_RosterSection.Main => "MainGroup",
        _ => Scope
    };
}

internal sealed class MP_RosterDefaults
{
    internal List<MP_RosterGroup> Groups { get; } = new();
    private readonly Dictionary<string, XElement> registrations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XElement> compatibilityRules = new(StringComparer.Ordinal);
    private bool autoCompatibility = true;
    private bool hasCompatibilityRules;
    internal bool Loaded { get; private set; }
    internal IEnumerable<string> RegisteredUnits => registrations.Keys;

    internal static MP_RosterDefaults Load(string root, Catalog catalog, StudioPaths paths)
    {
        var result = new MP_RosterDefaults();
        if (root == null) return result;
        string defs = Path.Combine(root, "1.7", "Defs");
        string folder = Path.Combine(defs, "UnitRosters");
        if (!Directory.Exists(folder)) return result;
        var active = ModSources.ActivePackages(paths);
        var packages = new HashSet<string>(active.Count > 0 ? active : catalog?.Sources.Select(source => source.PackageId) ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (string package in packages.Where(id => id.EndsWith("_steam", StringComparison.OrdinalIgnoreCase)).ToArray()) packages.Add(package[..^6]);
        List<XElement> Read(string file)
            => File.Exists(file) ? (MP_ProfileXml.Read(file)?.Elements().Where(node => Catalog.Allowed(node, packages)).ToList() ?? []) : [];
        List<XElement> ReadRoster(string name) => Read(Path.Combine(folder, "MP_Roster_" + name + ".xml"));
        IEnumerable<XElement> Of(XElement node, string key) => node?.Element(key)?.Elements("li").Where(li => Catalog.Allowed(li, packages)) ?? [];

        var categories = Read(Path.Combine(defs, "TacticalDrop", "MP_OrdinaryDrops.xml"))
            .Where(node => node.Name.LocalName.EndsWith(".MP_DropCategoryDef", StringComparison.Ordinal))
            .ToDictionary(node => V(node, "defName"), node => V(node, "MP_weight", "1"));
        foreach (XElement node in ReadRoster("OrdinaryUnits"))
            if (V(node, "MP_pawnKind") is string id) result.registrations.TryAdd(id, node);
        foreach (XElement strategy in ReadRoster("OrdinaryStrategies"))
        {
            string id = V(strategy, "defName");
            if (id == null) continue;
            string[] cp = V(strategy, "MP_targetCP", "120~420").Split('~');
            string weight = V(strategy, "MP_weight", "-1");
            if (Number(weight) < 0) weight = categories.GetValueOrDefault(V(strategy, "MP_category", ""), "1");
            var settings = new Dictionary<string, string>
            {
                ["weight"] = weight, ["filter"] = V(strategy, "MP_filter", "MP_Mixed"),
                ["min"] = V(strategy, "MP_minCount", "1"), ["max"] = V(strategy, "MP_maxCount", "3"),
                ["cpMin"] = cp[0], ["cpMax"] = cp[^1], ["heavy"] = V(strategy, "MP_allowHeavy", "False")
            };
            var members = new Dictionary<string, Dictionary<string, string>>();
            foreach (XElement node in Of(strategy, "MP_units"))
                if (V(node, "MP_kind") is string unit) members.TryAdd(unit, new() { ["weight"] = V(node, "MP_weight", "1") });
            result.Groups.Add(new(MP_RosterSection.Ordinary, id, V(strategy, "label", id), settings, members,
                V(strategy, "MP_zone") == "MP_Pincer", Of(strategy, "MP_allow").Select(node => node.Value).ToHashSet(),
                Of(strategy, "MP_deny").Select(node => node.Value).ToHashSet()));
        }
        foreach (XElement main in ReadRoster("PurgeMain"))
            foreach (XElement group in Of(main, "MP_groups"))
            {
                string unit = V(group, "pawnKindDefName"), id = V(group, "MP_id", unit);
                if (id == null) continue;
                var members = new Dictionary<string, Dictionary<string, string>>();
                foreach (XElement variant in Of(group, "variants"))
                    if (V(variant, "pawnKindDefName") is string name) members.TryAdd(name, new() { ["weight"] = V(variant, "weight", "1") });
                if (group.Element("variants") == null && unit != null) members.TryAdd(unit, new() { ["weight"] = "1" });
                string label = id == "Militor" ? "小镰系列" : catalog?.Find("Pawn", id)?.Label ?? id;
                result.Groups.Add(new(MP_RosterSection.Main, id, label, new() { ["weight"] = V(group, "weight", "1") }, members));
            }
        foreach (XElement cocoon in ReadRoster("Cocoon"))
        {
            var members = new Dictionary<string, Dictionary<string, string>>();
            foreach (XElement node in Of(cocoon, "MP_units"))
            {
                if (V(node, "pawnKindDefName") is not string unit) continue;
                members.TryAdd(unit, new()
                {
                    ["family"] = V(node, "family", unit), ["variant"] = V(node, "variantId", "Standard"),
                    ["default"] = V(node, "isDefault", "True"), ["role"] = V(node, "role", "Ranged"),
                    ["tier"] = V(node, "tier", "1"), ["cost"] = V(node, "variantCost", "-1"),
                    ["weight"] = V(node, "selectionWeight", "1")
                });
            }
            result.Groups.Add(new(MP_RosterSection.Cocoon, "Cocoon", "机械卵鞘", new(), members));
        }
        foreach (XElement rule in ReadRoster("Compatibility"))
        {
            result.hasCompatibilityRules = true;
            result.autoCompatibility = IsTrue(V(rule, "MP_autoEnabled", "True"));
            foreach (XElement unit in Of(rule, "MP_rules"))
                if (V(unit, "MP_kind") is string id) result.compatibilityRules.TryAdd(id, unit);
        }
        result.Loaded = result.Groups.Count > 0;
        return result;
    }

    internal static MP_RosterGroup Fallback(MP_RosterSection section, string id, string label)
        => new(section, id, label, new(), new());

    internal bool? InheritedEnabled(MP_RosterGroup group, string unit, string package, MP_RosterOverrides draft)
    {
        bool member = group.Entries.ContainsKey(unit);
        if (group.Section == MP_RosterSection.Main) return unit != "Mech_WarUrchin" && member;
        if (group.Section != MP_RosterSection.Ordinary) return member;
        if (registrations.TryGetValue(unit, out var registration) && (IsTrue(V(registration, "MP_disabled")) ||
            registration.Element("MP_strategies") is XElement strategies && strategies.HasElements && !strategies.Elements().Any(node => node.Value == group.Id)))
            return false;
        if (group.Denied?.Contains(unit) == true || group.Allowed?.Count > 0 && !group.Allowed.Contains(unit)) return false;
        if (compatibilityRules.TryGetValue(unit, out var rule))
            return IsTrue(V(rule, "MP_enabled")) && (rule.Element("MP_strategies")?.HasElements != true ||
                rule.Element("MP_strategies").Elements().Any(node => node.Value == group.Id));
        if (member) return true;
        if (!ThirdParty(package)) return false;
        return AutoEnabled(draft, package) ? null : false;
    }

    internal bool GlobalAuto => !hasCompatibilityRules || autoCompatibility;
    internal bool AutoEnabled(MP_RosterOverrides draft, string package)
        => IsTrue(draft.Get("Compatibility", "Global", "enabled", GlobalAuto.ToString())) &&
            IsTrue(draft.Get("Compatibility", package?.ToLowerInvariant(), "enabled", "True"));

    internal string MemberDefault(MP_RosterGroup group, string unit, string field)
    {
        if (group.Entries.TryGetValue(unit, out var options) && options.TryGetValue(field, out string value)) return value;
        if (group.Section == MP_RosterSection.Cocoon)
            return field switch { "family" => unit, "variant" => "Standard", "default" => "True", "tier" or "weight" => "1", "cost" => "-1", "role" => "Ranged", _ => null };
        var registration = group.Section == MP_RosterSection.Ordinary ? registrations.GetValueOrDefault(unit) : null;
        return field switch
        {
            "weight" => V(registration, "MP_selectionWeight", "1"), "role" => V(registration, "MP_role", "MP_Auto"),
            "class" => V(registration, "MP_weightClass", "MP_Auto"), "exception" => V(registration, "MP_meleeException", "False"),
            "breacher" => V(registration, "MP_breacher", "False"), "siege" => V(registration, "MP_siege", "False"), _ => null
        };
    }

    internal string Validate(MP_RosterOverrides draft)
    {
        foreach (var (id, entry) in draft.Entries)
            foreach (var (field, value) in entry.Values)
            {
                if (field is not ("weight" or "min" or "max" or "cpMin" or "cpMax" or "tier" or "cost")) continue;
                double number = Number(value);
                if (!double.IsFinite(number) || number > float.MaxValue || number < 0 && (field != "cost" || number != -1) ||
                    field == "weight" && number > 1000 || (field is "min" or "max" or "tier") &&
                    (number != Math.Truncate(number) || number > int.MaxValue))
                    return $"{id.Unit} 的 {field} 无效。";
            }
        foreach (MP_RosterGroup group in Groups.Where(group => group.Section == MP_RosterSection.Ordinary))
        {
            double Value(string key) => Number(draft.Get("Strategy", group.Id, key, group.Settings.GetValueOrDefault(key)));
            if (Value("min") < (group.Pincer ? 4 : 1) || Value("max") > 6 || Value("min") > Value("max") ||
                Value("cpMin") <= 0 || Value("cpMax") < Value("cpMin"))
                return $"{group.Label} 的数量或 CP 范围无效。";
        }
        var cocoon = Groups.FirstOrDefault(group => group.Section == MP_RosterSection.Cocoon) ??
            Fallback(MP_RosterSection.Cocoon, "Cocoon", "机械卵鞘");
        foreach (var key in draft.Entries.Keys.Where(key => key.Scope == "Cocoon"))
        {
            string Value(string field) => draft.Get(key.Scope, key.Unit, field, MemberDefault(cocoon, key.Unit, field));
            if (!IsTrue(draft.Get(key.Scope, key.Unit, "enabled", "True")) || Number(Value("weight")) == 0) continue;
            if (string.IsNullOrWhiteSpace(Value("family")) || string.IsNullOrWhiteSpace(Value("role")) ||
                (!IsTrue(Value("default")) && string.IsNullOrWhiteSpace(Value("variant"))) || Number(Value("tier")) < 1)
                return $"{key.Unit} 的卵鞘族系、角色或变种设置无效。";
        }
        return null;
    }

    internal static bool ThirdParty(string package) => !string.IsNullOrWhiteSpace(package) &&
        !package.Equals("anno.mechprotocol", StringComparison.OrdinalIgnoreCase) &&
        !package.StartsWith("ludeon.rimworld", StringComparison.OrdinalIgnoreCase);

    internal static bool IsTrue(string value) => bool.TryParse(value, out bool result) && result;
    private static double Number(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : double.NaN;
    private static string V(XElement node, string child, string fallback = null) => ((string)node?.Element(child))?.Trim() ?? fallback;
}
