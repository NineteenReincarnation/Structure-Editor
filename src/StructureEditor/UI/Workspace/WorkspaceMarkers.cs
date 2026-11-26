namespace StructureEditor;

public partial class MainForm
{
    private void EditMarkerName(bool rename)
    {
        if (canvas.Document == null || canvas.Catalog == null) return;
        using var dialog = new Form
        {
            Text = rename ? "重命名锚点" : "放置命名锚点",
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            ClientSize = new(398, 110), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
            Font = Font, BackColor = MP_StudioTheme.Panel, ForeColor = MP_StudioTheme.Text
        };
        var field = new TextBox
        {
            Text = rename ? canvas.Selected?.DefName : "", AccessibleName = "锚点名称",
            Bounds = new(12, 12, 374, 25), BorderStyle = BorderStyle.FixedSingle,
            BackColor = MP_StudioTheme.Input, ForeColor = MP_StudioTheme.Text
        };
        var hint = new Label
        {
            Text = "放置同名的 .Facing 锚点可在画布显示朝向", AutoSize = true,
            Location = new(12, 41), ForeColor = muted
        };
        var confirm = MakeButton(rename ? "重命名" : "选择位置", 188, 72, 110);
        var cancel = MakeButton("取消", 306, 72, 80);
        confirm.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;
        dialog.Controls.AddRange([field, hint, confirm, cancel]);
        dialog.AcceptButton = confirm;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string name = field.Text.Trim();
        if (rename) canvas.RenameSelectedMarker(name);
        else
        {
            SelectCanvasLayer("Marker");
            canvas.VisibleLayers.Add("Marker");
            canvas.UseMarkerBrush(name);
            ShowSelection();
        }
    }
}
