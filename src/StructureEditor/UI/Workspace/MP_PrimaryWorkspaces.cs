using System.Windows.Forms.Integration;
using StructureEditor.Compatibility;

namespace StructureEditor;

public partial class MainForm
{
    private MP_SectionTabs primaryWorkspaces;
    private ElementHost raidWealthHost;
    private MP_RaidWealthView raidWealthView;
    private ToolStripMenuItem[] structureMenus;
    private string raidWealthConfig;
    internal bool InRaidWealth => primaryWorkspaces?.SelectedIndex == 1;

    private Control BuildPrimaryWorkspaces(Control structure)
    {
        primaryWorkspaces = new MP_SectionTabs
        {
            Name = "PrimaryWorkspaces", Dock = DockStyle.Fill, BackColor = surface,
            AccessibleName = "主工作区"
        };
        var structures = new TabPage("结构编辑");
        structures.Controls.Add(structure);
        primaryWorkspaces.AddPage(structures);
        raidWealthHost = new ElementHost { Name = "RaidWealthWorkspace", Dock = DockStyle.Fill, BackColor = surface };
        var wealth = new TabPage("袭击财富线");
        wealth.Controls.Add(raidWealthHost);
        primaryWorkspaces.AddPage(wealth);
        primaryWorkspaces.MP_NavigateRegion = _ =>
        {
            if (InRaidWealth) raidWealthView?.FocusSearch();
            else MP_FocusKeyboardPane(MP_KeyboardPane.Documents);
        };
        primaryWorkspaces.SelectedIndexChanged += (_, _) =>
        {
            foreach (ToolStripMenuItem menu in structureMenus) menu.Enabled = !InRaidWealth;
            UpdateTitle();
            if (!InRaidWealth) return;
            canvas.FinishEdit();
            ShowRaidWealthWorkspace();
        };
        return primaryWorkspaces;
    }

    internal void SelectPrimaryWorkspace(bool wealth)
    {
        primaryWorkspaces.SelectedIndex = wealth ? 1 : 0;
    }

    private void ShowRaidWealthWorkspace()
    {
        if (raidWealthView?.HasEdits == true) return;
        try
        {
            string config = string.IsNullOrWhiteSpace(Program.Paths.ModsConfigPath)
                ? ModSources.DefaultConfig : Program.Paths.ModsConfigPath;
            string modFolder = catalog?.Sources.FirstOrDefault(source =>
                string.Equals(source.PackageId, "anno.mechprotocol", StringComparison.OrdinalIgnoreCase))?.Root;
            var store = new MP_RaidWealthStore(Path.GetDirectoryName(Path.GetFullPath(config)),
                modFolder == null ? null : Path.GetFileName(modFolder));
            if (raidWealthView != null && string.Equals(raidWealthConfig, store.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                raidWealthView.RefreshConfiguration(store.Load, store.Save);
                return;
            }

            raidWealthView = new MP_RaidWealthView(catalog, store.Load, store.Save, store.FilePath,
                () => MessageBox.Show(this, "放弃未保存的财富门槛修改？", "袭击财富线",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes);
            raidWealthConfig = store.FilePath;
            raidWealthHost.Child = raidWealthView;
        }
        catch (Exception error)
        {
            raidWealthView = null;
            raidWealthConfig = null;
            raidWealthHost.Child = MP_RaidWealthView.LoadFailure(error.Message, ShowRaidWealthWorkspace);
        }
    }

    private bool ConfirmRaidWealthClose()
    {
        if (raidWealthView?.HasEdits != true) return true;
        return MessageBox.Show(this, "保存袭击财富线的修改？", "袭击财富线",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) switch
        {
            DialogResult.Yes => raidWealthView.Save(),
            DialogResult.No => true,
            _ => false
        };
    }
}
