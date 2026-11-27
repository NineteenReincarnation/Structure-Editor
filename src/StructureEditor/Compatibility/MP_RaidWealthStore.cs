using System.Globalization;
using System.Xml.Linq;

namespace StructureEditor.Compatibility;

internal sealed class MP_RaidWealthStore
{
    internal const long Wan = 10_000;
    internal const long AxisMaximum = 100 * Wan;
    private const string FileName = "MP_RaidWealthThresholds.xml";
    private const string LegacyFileName = "Mod_MechProtocol_MechProtocolMod.xml";
    private readonly string configDirectory, preferredLegacyPath;
    internal string FilePath { get; }

    internal MP_RaidWealthStore(string configDirectory, string modFolder = null)
    {
        this.configDirectory = configDirectory;
        FilePath = Path.Combine(configDirectory, FileName);
        preferredLegacyPath = string.IsNullOrWhiteSpace(modFolder)
            ? Path.Combine(configDirectory, LegacyFileName)
            : Path.Combine(configDirectory, $"Mod_{modFolder}_MechProtocolMod.xml");
    }

    internal Dictionary<string, long> Load()
    {
        if (File.Exists(FilePath)) return ReadThresholdFile();
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        string legacyPath = FindLegacyPath();
        if (legacyPath == null) return result;

        XElement settings = ReadXml(legacyPath)?.Element("ModSettings");
        if (settings == null) throw new InvalidDataException("无法识别 MechProtocol 的旧设置文件。");
        XElement thresholds = settings.Element("MP_RaidWealthThresholds");
        if (thresholds == null || !thresholds.HasElements) return result;

        var keys = thresholds.Element("keys")?.Elements("li").ToArray();
        var values = thresholds.Element("values")?.Elements("li").ToArray();
        if (keys == null || values == null || keys.Length != values.Length)
            throw new InvalidDataException("旧财富配置的机械体与门槛数量不一致。");

        bool wanScale = bool.TryParse((string)settings.Element("MP_RaidWealthUsesWanScale"), out bool current) && current;
        for (int i = 0; i < keys.Length; i++)
        {
            string id = keys[i].Value;
            if (string.IsNullOrWhiteSpace(id) || !long.TryParse(values[i].Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out long amount))
                throw new InvalidDataException("旧财富配置含有无效的机械体或门槛。");
            if (amount <= 0) continue;
            if (!result.TryAdd(id, wanScale ? amount : checked(amount * 10)))
                throw new InvalidDataException("旧财富配置含有重复的机械体。");
        }
        return result;
    }

    private string FindLegacyPath()
    {
        if (File.Exists(preferredLegacyPath)) return preferredLegacyPath;
        string standard = Path.Combine(configDirectory, LegacyFileName);
        if (File.Exists(standard)) return standard;
        if (!Directory.Exists(configDirectory)) return null;
        string[] candidates = Directory.EnumerateFiles(configDirectory, "Mod_*_MechProtocolMod.xml").Take(2).ToArray();
        if (candidates.Length > 1)
            throw new InvalidDataException("找到多份旧财富配置。请先在素材来源中加载所使用的 MechProtocol 模组。");
        return candidates.FirstOrDefault();
    }

    private Dictionary<string, long> ReadThresholdFile()
    {
        XElement root = ReadXml(FilePath);
        if (root?.Name != "RaidWealthThresholds" || (string)root.Attribute("version") != "1")
            throw new InvalidDataException("无法识别袭击财富线配置格式。");

        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (XElement node in root.Elements())
        {
            string id = (string)node.Attribute("defName");
            if (node.Name != "threshold" || string.IsNullOrWhiteSpace(id)
                || !long.TryParse((string)node.Attribute("amount"), NumberStyles.None,
                    CultureInfo.InvariantCulture, out long amount) || amount <= 0 || !result.TryAdd(id, amount))
                throw new InvalidDataException("袭击财富线配置含有无效或重复的门槛。");
        }
        return result;
    }

    private static XElement ReadXml(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return XDocument.Load(input).Root;
    }

    internal void Save(IReadOnlyDictionary<string, long> draft, IReadOnlyDictionary<string, long> baseline)
    {
        if (draft.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value <= 0))
            throw new InvalidDataException("无法保存无效的袭击财富门槛。");
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
        using var writeLock = new FileStream(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        if (!Same(Load(), baseline))
            throw new IOException("财富配置已在其他窗口修改。请重新打开袭击财富线后再编辑。");

        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var xml = new XDocument(new XElement("RaidWealthThresholds", new XAttribute("version", 1),
                    draft.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair =>
                        new XElement("threshold", new XAttribute("defName", pair.Key), new XAttribute("amount", pair.Value)))));
                xml.Save(output);
            }
            File.Move(temporary, FilePath, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static bool Same(IReadOnlyDictionary<string, long> left, IReadOnlyDictionary<string, long> right)
        => left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out long value) && value == pair.Value);

    internal static string Format(long amount) => (amount / (decimal)Wan).ToString("0.####", CultureInfo.CurrentCulture) + "w";

    internal static bool TryParseAmount(string input, out long amount)
    {
        amount = 0;
        string text = input.Trim();
        if (text.EndsWith("w", StringComparison.OrdinalIgnoreCase) || text.EndsWith("万", StringComparison.Ordinal))
            text = text[..^1].TrimEnd();
        const NumberStyles style = NumberStyles.AllowDecimalPoint;
        if ((!decimal.TryParse(text, style, CultureInfo.CurrentCulture, out decimal wan)
                && !decimal.TryParse(text, style, CultureInfo.InvariantCulture, out wan)) || wan > long.MaxValue / (decimal)Wan)
            return false;
        decimal raw = wan * Wan;
        if (raw != decimal.Truncate(raw)) return false;
        amount = (long)raw;
        return true;
    }
}
