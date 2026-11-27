using System.Xml.Linq;

namespace StructureEditor;

// All structure JSON/XML IO and safe overwrite/backup rules live here.
// No WinForms, WPF, workspace controls or global Program state.
internal static class StructureStorage
{
    internal static void ExportXml(StructureDocument document, Catalog catalog, string path, string profile)
    {
        if (!path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请使用 .xml 后缀保存结构。");
        if (catalog == null) throw new InvalidOperationException("素材仍在加载，请稍后导出。");
        MP_ExportReview.Result review = MP_ExportReview.Inspect(document, catalog, "Framework");
        if (!review.CanExport)
            throw new InvalidOperationException(string.Join("\n", review.Issues.Where(i => i.IsError).Take(12).Select(i => i.Message)));
        var xml = ExportDependencies.Xml(document, catalog, "Framework");
        if (File.Exists(path))
        {
            XDocument existing = XDocument.Load(path);
            XElement root = existing.Root ?? throw new InvalidOperationException("输出 XML 没有根节点。");
            if (root.Name.LocalName != "Defs")
            {
                if (root.Name.LocalName is not ("StructureFramework.StructureDef" or "PrefabDef"
                    or "StructureEditor.StructureDef" or "MechProtocol.MP_StructureDef")
                    || (string)root.Element("defName") != document.DefName)
                    throw new InvalidOperationException("目标文件并非同名结构 XML，不会覆盖。");
                existing = new XDocument(existing.Declaration, new XElement("Defs", new XElement(root)));
                root = existing.Root!;
            }
            var current = root.Elements().ToList();
            string extensionId = ExportDependencies.MP_EnhancedName(document.DefName);
            // A single unrelated definition must never be replaced by export.
            if (current.Count == 1)
            {
                string oldId = (string)current[0].Element("defName");
                if (oldId != document.DefName && oldId != extensionId)
                    throw new InvalidOperationException("目标 XML 属于另一份结构，请更换输出文件。");
            }
            var produced = xml.Root!.Elements().ToList();
            foreach (XElement item in produced)
            {
                string id = (string)item.Element("defName");
                var old = current.FirstOrDefault(e =>
                    string.Equals((string)e.Element("defName"), id, StringComparison.Ordinal));
                if (old != null) old.ReplaceWith(new XElement(item));
                else root.Add(new XElement(item));
            }
            // Only remove the editor-owned conditional companion if the user
            // switched away from Universal. Never touch other definitions.
            if (!produced.Any(e => (string)e.Element("defName") == extensionId))
                foreach (XElement leftover in root.Elements().Where(e =>
                    (string)e.Element("defName") == extensionId
                    && e.Name.LocalName == "StructureFramework.StructureDef"
                    && e.Attribute("MayRequire") != null).ToList())
                    leftover.Remove();
            xml = existing;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        BackupExisting(path);
        string temp = path + ".writing";
        xml.Save(temp); File.Move(temp, path, true);
    }
    internal static void BackupExisting(string path)
    {
        if (!File.Exists(path)) return;
        string folder = Path.Combine(MP_DataDirectories.BackupDirectory, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder); File.Copy(path, Path.Combine(folder, Path.GetFileName(path)));
    }
    public static string ResolveTarget(string currentFile, string previousId, string id, string folder, bool relocate)
    {
        if (relocate || string.IsNullOrWhiteSpace(currentFile)) return Path.Combine(folder, id + ".xml");
        if (currentFile.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && (previousId == null || previousId == id))
            return currentFile;
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(currentFile))!, id + ".xml");
    }
}
