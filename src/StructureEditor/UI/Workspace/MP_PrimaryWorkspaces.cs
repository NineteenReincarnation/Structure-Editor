using System.Windows.Forms.Integration;
using StructureEditor.Compatibility;

namespace StructureEditor;

public partial class MainForm
{
    private MP_SectionTabs primaryWorkspaces, raidPages;
    private ElementHost raidWealthHost, raidRosterHost;
    private MP_RaidWealthView raidWealthView;
    private MP_RaidRosterView raidRosterView;
    private ToolStripMenuItem[] structureMenus;
    private string raidWealthConfig, raidRosterConfig;
    internal bool InRaidWealth => primaryWorkspaces?.SelectedIndex == 1;
    internal bool InRaidRoster => InRaidWealth && raidPages?.SelectedIndex == 1;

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
        raidPages = new MP_SectionTabs { Name = "RaidSettingsPages", Dock = DockStyle.Fill, BackColor = surface, AccessibleName = "袭击设置" };
        raidWealthHost = new ElementHost { Name = "RaidWealthWorkspace", Dock = DockStyle.Fill, BackColor = surface };
        raidRosterHost = new ElementHost { Name = "RaidRosterWorkspace", Dock = DockStyle.Fill, BackColor = surface };
        var wealth = new TabPage("财富线");
        wealth.Controls.Add(raidWealthHost);
        raidPages.AddPage(wealth);
        var roster = new TabPage("袭击编组");
        roster.Controls.Add(raidRosterHost);
        raidPages.AddPage(roster);
        var raid = new TabPage("袭击设置");
        raid.Controls.Add(raidPages);
        primaryWorkspaces.AddPage(raid);
        primaryWorkspaces.MP_NavigateRegion = _ =>
        {
            if (InRaidWealth) raidPages.MP_FocusNavigation();
            else MP_FocusKeyboardPane(MP_KeyboardPane.Documents);
        };
        raidPages.MP_NavigateRegion = _ => FocusRaidSelection();
        raidPages.SelectedIndexChanged += (_, _) =>
        {
            if (!InRaidWealth) return;
            UpdateTitle();
            ShowCurrentRaidPage();
            QueueWorkspaceFocus();
        };
        primaryWorkspaces.SelectedIndexChanged += (_, _) =>
        {
            foreach (ToolStripMenuItem menu in structureMenus) menu.Enabled = !InRaidWealth;
            UpdateTitle();
            if (InRaidWealth)
            {
                canvas.FinishEdit();
                ShowCurrentRaidPage();
            }
            QueueWorkspaceFocus();
        };
        return primaryWorkspaces;
    }

    internal void SelectPrimaryWorkspace(bool wealth)
    {
        primaryWorkspaces.SelectedIndex = wealth ? 1 : 0;
    }

    private void ShowCurrentRaidPage()
    {
        if (InRaidRoster) ShowRaidRosterWorkspace();
        else ShowRaidWealthWorkspace();
    }

    private void FocusRaidSelection()
    {
        if (InRaidRoster) raidRosterView?.FocusSelection();
        else raidWealthView?.FocusSelection();
    }

    private void QueueWorkspaceFocus()
    {
        if (!IsHandleCreated || !Visible) return;
        BeginInvoke((Action)(() =>
        {
            if (IsDisposed || Disposing || (ActiveForm != this && !ContainsFocus)) return;
            if (InRaidWealth) FocusRaidSelection();
            else canvas.Focus();
        }));
    }

    private (string Config, string ModRoot) RaidProfilePaths()
    {
        string config = string.IsNullOrWhiteSpace(Program.Paths.ModsConfigPath)
            ? ModSources.DefaultConfig : Program.Paths.ModsConfigPath;
        string modRoot = catalog?.Sources.FirstOrDefault(source =>
            string.Equals(source.PackageId, "anno.mechprotocol", StringComparison.OrdinalIgnoreCase))?.Root;
        if (modRoot == null && !string.IsNullOrWhiteSpace(Program.Paths.GameRoot))
        {
            string fallback = Path.Combine(Program.Paths.GameRoot, "Mods", "MechProtocol");
            if (Directory.Exists(fallback)) modRoot = fallback;
        }
        return (Path.GetDirectoryName(Path.GetFullPath(config)), modRoot);
    }

    private void ShowRaidWealthWorkspace()
    {
        if (raidWealthView?.HasEdits == true) return;
        try
        {
            var (config, root) = RaidProfilePaths();
            var store = new MP_RaidWealthStore(config, Path.GetFileName(root));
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

    private void ShowRaidRosterWorkspace()
    {
        if (raidRosterView?.HasEdits == true) return;
        try
        {
            var (config, root) = RaidProfilePaths();
            var store = new MP_RosterProfile(config, Path.GetFileName(root));
            if (raidRosterView != null && string.Equals(raidRosterConfig, store.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                raidRosterView.RefreshConfiguration();
                return;
            }
            raidRosterView = new MP_RaidRosterView(store, catalog, root, Program.Paths,
                message => MessageBox.Show(this, message, "袭击编组", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes);
            raidRosterConfig = store.FilePath;
            raidRosterHost.Child = raidRosterView;
        }
        catch (Exception error)
        {
            raidRosterView = null;
            raidRosterConfig = null;
            raidRosterHost.Child = MP_RaidWealthView.LoadFailure(error.Message, ShowRaidRosterWorkspace, "编组配置读取失败");
        }
    }

    private bool HandleRaidKey(Keys key) => InRaidRoster
        ? raidRosterView?.HandleKey(key) == true
        : raidWealthView?.HandleKey(key) == true;

    private bool ConfirmRaidWealthClose()
    {
        if (raidWealthView?.HasEdits != true) return true;
        return MessageBox.Show(this, "保存袭击财富线的修改？", "袭击财富线",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) switch
        {
            DialogResult.Yes => SaveAndReveal(raidWealthView.Save, 0),
            DialogResult.No => true,
            _ => false
        };
    }

    private bool ConfirmRaidRosterClose()
    {
        if (raidRosterView?.HasEdits != true) return true;
        return MessageBox.Show(this, "保存袭击编组的修改？", "袭击编组",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) switch
        {
            DialogResult.Yes => SaveAndReveal(raidRosterView.Save, 1),
            DialogResult.No => true,
            _ => false
        };
    }

    private bool SaveAndReveal(Func<bool> save, int page)
    {
        if (save()) return true;
        raidPages.SelectedIndex = page;
        SelectPrimaryWorkspace(true);
        return false;
    }
}
