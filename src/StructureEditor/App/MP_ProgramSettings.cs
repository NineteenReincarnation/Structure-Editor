using System.Text.Json;

namespace StructureEditor;

// Persist settings at the same location and with the same JSON representation.
internal static partial class Program
{
    private static string DefaultSaveDirectoryFile => Path.Combine(DataDirectory, "default-save-directory.txt");

    internal static string DefaultSaveDirectory { get; private set; }

    private static void LoadDefaultSaveDirectory()
    {
        try
        {
            if (File.Exists(DefaultSaveDirectoryFile)) DefaultSaveDirectory = File.ReadAllText(DefaultSaveDirectoryFile).Trim();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static void SetDefaultSaveDirectory(string path)
    {
        if (selfTest) return;
        // This preference is independent of workspace autosaves and older app versions.
        string temporary = DefaultSaveDirectoryFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, path);
            File.Move(temporary, DefaultSaveDirectoryFile, true);
            DefaultSaveDirectory = path;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public static void SavePaths()
    {
        if (selfTest) return;
        Directory.CreateDirectory(DataDirectory);
        string temp=SettingsFile+".writing";
        File.WriteAllText(temp, JsonSerializer.Serialize(Paths, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp,SettingsFile,true);
    }
}
