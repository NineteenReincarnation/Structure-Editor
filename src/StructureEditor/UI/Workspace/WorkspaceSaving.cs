namespace StructureEditor;

public partial class MainForm
{
    private readonly TextBox saveFolderBox=new(){ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical};
    private void RefreshSaveLocation()
    {
        saveFolderBox.Text = Path.GetDirectoryName(ResolveSavePath());
        RefreshExportLocation();
    }
    private void SetSaveDirectory()
    {
        using FolderBrowserDialog dialog=new(){Description="选择工程保存目录",SelectedPath=OutputFolder,UseDescriptionForTitle=true};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        Program.SetDefaultSaveDirectory(dialog.SelectedPath);
        Program.Paths.SaveDirectory = dialog.SelectedPath;
        Program.SavePaths();
        saveLocationChanged = true;
        RefreshSaveLocation();
        status.Text = "工程保存目录：" + dialog.SelectedPath;
    }
    private string ResolveSavePath()
    {
        string library = Compatibility.MP_LayoutLocations.Library(catalog);
        bool native = Compatibility.MP_LayoutLocations.IsNativeDef(currentFile, library);
        return StructureStorage.ResolveTarget(native ? null : currentFile,
            activeDocument?.LastSavedId ?? activeDocument?.SourceId, document.DefName,
            native && !saveLocationChanged ? library : OutputFolder, saveLocationChanged);
    }

    private bool SaveDocument(bool choose)
    {
        if(namingSwitchDelay.Enabled)ResolveNamingSelection();
        CommitInspectorEdit(); CommitMetadata(); document.ValidateDefName();
        EnsureWorkspaceDocument();
        string path = ResolveSavePath();
        if(choose||currentFile==null)
        {
            using SaveFileDialog dialog=new(){Title="保存结构 XML",Filter="结构 XML|*.xml",InitialDirectory=Path.GetDirectoryName(path),FileName=Path.GetFileName(path),DefaultExt="xml",AddExtension=true};
            if(dialog.ShowDialog(this)!=DialogResult.OK)return false;path=dialog.FileName;
        }
        if (Compatibility.MP_LayoutLocations.IsNativeDef(path, Compatibility.MP_LayoutLocations.Library(catalog)))
            throw new InvalidOperationException("请把结构 XML 保存到 MechProtocol 的 1.7/StructureLayouts。");
        CheckWorkspaceSaveTarget(path);
        StructureStorage.ExportXml(document, catalog, path, "Framework");
        currentFile=path;saveLocationChanged=false;dirty=false;
        activeDocument.LastSavedId = document.DefName;
        activeDocument.LastXmlPath = path;
        Program.Paths.SaveDirectory=Path.GetDirectoryName(path);RememberDocument(path);PersistWorkspace();RefreshSaveLocation();UpdateTitle();
        if (MP_libraryLoaded) MP_ReloadLibrary();
        exportResult.Text = "结构已保存";
        exportResult.ForeColor = muted;
        exportResult.Visible = true;
        status.Text = "已保存结构：" + path;
        return true;
    }
    private void ExportBundle()
    {
        CommitInspectorEdit();CommitMetadata();
        var review=MP_ExportReview.Inspect(document,catalog,"Framework");
        if(!review.CanExport)throw new InvalidOperationException(string.Join("\n",review.Issues.Where(i=>i.IsError).Take(12).Select(i=>i.Message)));
        using FolderBrowserDialog folder=new(){Description="选择内容包的父目录（不会复制模组素材或 DLL）",SelectedPath=OutputFolder};if(folder.ShowDialog(this)!=DialogResult.OK)return;
        string result=ExportDependencies.Bundle(document,catalog,folder.SelectedPath,"Framework");status.Text="已导出独立结构包："+result;
    }
    private StructureDocument LoadChosenDefinition(string file)
    {
        if(file.EndsWith(".json",StringComparison.OrdinalIgnoreCase))return StructureDocument.Load(file,catalog);
        var choices = MP_structureHeaders.Read(file);
        if (choices.Count <= 1) return StructureDocument.Load(file, catalog, choices.Count == 1 ? choices[0].Id : null);
        using Form picker=new(){Text="选择要打开的结构",Size=new(540,430),StartPosition=FormStartPosition.CenterParent,Font=Font,BackColor=surface,ForeColor=text};
        ListBox list=new(){Dock=DockStyle.Fill,BackColor=surface,ForeColor=text};foreach(var choice in choices)list.Items.Add(choice.Id);list.SelectedIndex=0;
        Button open=MakeButton("打开",0,0,90);open.Dock=DockStyle.Bottom;open.Click+=(_,_)=>picker.DialogResult=DialogResult.OK;list.DoubleClick+=(_,_)=>picker.DialogResult=DialogResult.OK;picker.Controls.Add(list);picker.Controls.Add(open);
        return picker.ShowDialog(this)==DialogResult.OK?StructureDocument.Load(file,catalog,list.SelectedItem?.ToString()):null;
    }
    private void RememberDocument(string path)
    {
        Program.Paths.LastDocument=path;Program.Paths.LastDefinition=document.DefName;Program.Paths.RecentDocuments.RemoveAll(p=>p.Equals(path,StringComparison.OrdinalIgnoreCase));Program.Paths.RecentDocuments.Insert(0,path);
        Program.Paths.RecentDocuments=Program.Paths.RecentDocuments.Take(12).ToList();Program.SavePaths();
    }
}
