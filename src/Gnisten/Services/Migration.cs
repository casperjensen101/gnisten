using System.IO;
using Microsoft.Win32;

namespace Gnisten;

/// <summary>
/// The app used to be called WinFloatBar. On first start under the new name this moves the old
/// settings, files and startup entry across, so nothing is lost. Does nothing once done.
/// </summary>
internal static class Migration
{
    private const string OldName = "WinFloatBar";

    public static void FromOldName()
    {
        MoveSettings();
        MoveFiles();
        MoveStartupEntry();
        RemoveOldNotificationId();
    }

    /// <summary>HKCU\Software\WinFloatBar → HKCU\Software\Gnisten (only if there are no new settings yet).</summary>
    private static void MoveSettings()
    {
        try
        {
            using var old = Registry.CurrentUser.OpenSubKey($@"Software\{OldName}");
            if (old == null || Registry.CurrentUser.OpenSubKey(@"Software\Gnisten") != null) return;
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Gnisten"))
                foreach (string name in old.GetValueNames())
                    key.SetValue(name, old.GetValue(name)!, old.GetValueKind(name));
            old.Close();
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\{OldName}", throwOnMissingSubKey: false);
        }
        catch
        {
        }
    }

    /// <summary>%AppData%\WinFloatBar (shelf, notes, launch items, colours) → %AppData%\Gnisten.</summary>
    private static void MoveFiles()
    {
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string oldDir = Path.Combine(appData, OldName), newDir = Path.Combine(appData, "Gnisten");
            if (Directory.Exists(oldDir) && !Directory.Exists(newDir)) Directory.Move(oldDir, newDir);
        }
        catch
        {
        }
    }

    /// <summary>Start with Windows: replace the old Run entry with one for this exe.</summary>
    private static void MoveStartupEntry()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (run?.GetValue(OldName) == null) return;
            run.DeleteValue(OldName, throwOnMissingValue: false);
            run.SetValue("Gnisten", $"\"{Environment.ProcessPath}\"");
        }
        catch
        {
        }
    }

    private static void RemoveOldNotificationId()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\AppUserModelId\{OldName}", throwOnMissingSubKey: false);
        }
        catch
        {
        }
    }
}
