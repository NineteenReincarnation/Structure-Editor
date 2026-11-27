using System.Xml.Linq;

namespace StructureEditor.Compatibility;

internal static class MP_ProfileXml
{
    internal static XElement ReadLegacy(string directory, string modFolder)
    {
        string standard = Path.Combine(directory, "Mod_MechProtocol_MechProtocolMod.xml");
        string preferred = string.IsNullOrWhiteSpace(modFolder) ? standard : Path.Combine(directory, $"Mod_{modFolder}_MechProtocolMod.xml");
        string file = File.Exists(preferred) ? preferred : File.Exists(standard) ? standard : null;
        if (file == null && Directory.Exists(directory))
        {
            string[] candidates = Directory.EnumerateFiles(directory, "Mod_*_MechProtocolMod.xml").Take(2).ToArray();
            if (candidates.Length > 1) throw new InvalidDataException("找到多份旧配置。请加载当前使用的 MechProtocol 模组。");
            file = candidates.FirstOrDefault();
        }
        if (file == null) return null;
        return Read(file)?.Element("ModSettings") ?? throw new InvalidDataException("无法识别 MechProtocol 的旧设置文件。");
    }

    internal static XElement Read(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return XDocument.Load(input).Root;
    }

    internal static void Write(string path, Func<XElement> create)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using var writeLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        var document = new XDocument(create());
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                document.Save(output);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
