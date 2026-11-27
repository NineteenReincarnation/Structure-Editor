namespace StructureEditor;

public partial class MainForm
{
    private readonly TextBox xmlPathBox = new() { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly Label exportResult = new() { AutoEllipsis = true };
    private readonly Label MP_exportReviewStatus = new() { AutoSize = true };
    private readonly Label MP_exportDependencySummary = new() { AutoSize = true };
    private readonly TextBox MP_exportReviewDetails = new()
    {
        ReadOnly = true, Multiline = true, WordWrap = true,
        ScrollBars = ScrollBars.Vertical, Height = 103
    };
    private readonly System.Windows.Forms.Timer MP_exportReviewTimer = new() { Interval = 360 };
    private Button MP_exportPrimary;

    private void MP_ScheduleExportReview()
    {
        if (IsDisposed || Disposing || MP_exportReviewStatus == null) return;
        MP_exportReviewTimer.Stop();
        if (catalog == null)
        {
            MP_exportReviewStatus.Text = "正在准备素材与导出检查…";
            if (MP_exportPrimary != null) MP_exportPrimary.Enabled = false;
            return;
        }
        MP_exportReviewTimer.Start();
    }

    private void MP_RefreshExportReview()
    {
        if (IsDisposed || Disposing) return;
        MP_exportReviewTimer.Stop();
        var review = MP_ExportReview.Inspect(document, catalog, "Framework");
        if (MP_exportReviewStatus.Text != review.Summary)
            MP_exportReviewStatus.Text = review.Summary;
        MP_exportReviewStatus.ForeColor = review.Errors > 0 ? Color.FromArgb(239, 151, 139)
            : review.Warnings > 0 ? Color.FromArgb(218, 185, 120) : Color.FromArgb(129, 206, 166);
        MP_exportStatusDot.SetState(review.Errors, review.Warnings);
        string dependencies = review.Dependencies.Count == 0
            ? "依赖：仅原版基础内容"
            : "依赖：" + string.Join("、", review.Dependencies.Select(x => x.Name ?? x.PackageId).Take(5))
                + (review.Dependencies.Count > 5 ? $" 等 {review.Dependencies.Count} 项" : "");
        if (MP_exportDependencySummary.Text != dependencies)
            MP_exportDependencySummary.Text = dependencies;
        string details = string.Join(Environment.NewLine,
            review.Issues.Select(x => (x.IsError ? "[错误] " : "[提醒] ") + x.Message));
        if (MP_exportReviewDetails.Text != details)
            MP_exportReviewDetails.Text = details;
        MP_exportReviewDetails.Visible = review.Issues.Count != 0;
        MP_exportPrimary.Enabled = review.CanExport;

    }

    private void RefreshExportLocation()
    {
        string nextPath = ResolveSavePath();
        if (xmlPathBox.Text != nextPath) xmlPathBox.Text = nextPath;
        MP_ScheduleExportReview();
    }
}
