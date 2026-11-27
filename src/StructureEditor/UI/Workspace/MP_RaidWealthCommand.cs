using System.Windows.Forms.Integration;
using StructureEditor.Compatibility;

namespace StructureEditor;

public partial class MainForm
{
    private void OpenRaidWealth()
    {
        string config = string.IsNullOrWhiteSpace(Program.Paths.ModsConfigPath)
            ? ModSources.DefaultConfig : Program.Paths.ModsConfigPath;
        string modFolder = catalog?.Sources.FirstOrDefault(source =>
            string.Equals(source.PackageId, "anno.mechprotocol", StringComparison.OrdinalIgnoreCase))?.Root;
        var store = new MP_RaidWealthStore(Path.GetDirectoryName(Path.GetFullPath(config)),
            modFolder == null ? null : Path.GetFileName(modFolder));
        using var window = new Form
        {
            Text = "袭击财富线 · MechProtocol", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(960, 640), MinimumSize = new Size(650, 490),
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
            BackColor = MP_StudioTheme.Window, Icon = Icon
        };
        var baseline = store.Load();
        var view = new MP_RaidWealthView(catalog, baseline, draft => store.Save(draft, baseline),
            store.FilePath, window.Close);
        window.Controls.Add(new ElementHost { Child = view, Dock = DockStyle.Fill });
        window.FormClosing += (_, e) =>
        {
            if (view.HasEdits)
                e.Cancel = MessageBox.Show(window, "放弃尚未保存的财富门槛？", window.Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes;
        };
        window.ShowDialog(this);
    }
}
