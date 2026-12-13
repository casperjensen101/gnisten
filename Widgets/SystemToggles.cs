using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Gnisten.Widgets;

/// <summary>
/// Do Not Disturb and dark mode, switched the way Windows' own quick settings do.
/// Each getter returns null when the setting isn't available on this PC.
/// </summary>
internal static class SystemToggles
{
    // ---- Do Not Disturb ----
    // Windows' own notification settings object (what the Settings app uses). Do Not Disturb is the
    // "priority only" profile; "unrestricted" is off.

    [ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IQuietHoursSettings
    {
        [PreserveSig] int get_UserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] out string profileId);
        [PreserveSig] int put_UserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] string profileId);
    }

    private static readonly Guid QuietHoursSettingsClass = new("f53321fa-34f8-4b7f-b9a3-361877cb94cf");
    private const string ProfileOff = "Microsoft.QuietHoursProfile.Unrestricted";
    private const string ProfileDnd = "Microsoft.QuietHoursProfile.PriorityOnly";

    private static IQuietHoursSettings? _quietHours;

    private static IQuietHoursSettings? QuietHours
    {
        get
        {
            try
            {
                return _quietHours ??= (IQuietHoursSettings?)Activator.CreateInstance(Type.GetTypeFromCLSID(QuietHoursSettingsClass)!);
            }
            catch
            {
                return null;
            }
        }
    }

    public static bool? DoNotDisturb
    {
        get
        {
            try
            {
                return QuietHours is { } q && q.get_UserSelectedProfile(out var profile) == 0 ? profile != ProfileOff : null;
            }
            catch
            {
                return null;
            }
        }
        set
        {
            try { QuietHours?.put_UserSelectedProfile(value == true ? ProfileDnd : ProfileOff); } catch { }
        }
    }

    // ---- Dark mode ----

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool? DarkMode
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int light ? light == 0 : null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(PersonalizeKey);
            int light = value == true ? 0 : 1;
            key.SetValue("AppsUseLightTheme", light, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", light, RegistryValueKind.DWord);
            BroadcastSettingChange("ImmersiveColorSet"); // apps and the taskbar repaint
        }
    }

    // ---- Helpers ----

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, string lParam,
        int flags, int timeout, out IntPtr result);

    private static void BroadcastSettingChange(string area)
    {
        const int WM_SETTINGCHANGE = 0x001A, SMTO_ABORTIFHUNG = 0x0002;
        SendMessageTimeout(new IntPtr(0xFFFF), WM_SETTINGCHANGE, IntPtr.Zero, area, SMTO_ABORTIFHUNG, 1000, out _);
    }
}
