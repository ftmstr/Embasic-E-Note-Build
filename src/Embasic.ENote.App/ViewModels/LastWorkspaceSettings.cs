using System.IO;
using System.Text.Json;

namespace Embasic.ENote.App.ViewModels;

internal sealed class LastWorkspaceSettings
{
    // A single absolute path, including a maximum-length Windows path escaped as JSON.
    private const int MaxBytes = 256 * 1024;

    private static string SettingsPath()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local)) throw new IOException("Local application data is unavailable.");
        return Path.Combine(local, "Embasic", "ENote", "last-workspace.json");
    }

    public string? Read()
    {
        try
        {
            using var file = new FileStream(SettingsPath(), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete);
            if (file.Length is 0 or > MaxBytes) throw new InvalidDataException();
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            string? path = JsonSerializer.Deserialize<string>(bytes);
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                throw new InvalidDataException();
            return path;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public void Forget()
    {
        try { File.Delete(SettingsPath()); }
        catch (DirectoryNotFoundException) { }
    }

    public void Save(string path)
    {
        string target = SettingsPath();
        string directory = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(directory);
        string staging = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, path);
                file.Flush(flushToDisk: true);
            }
            File.Move(staging, target, overwrite: true);
        }
        finally { File.Delete(staging); }
    }
}
