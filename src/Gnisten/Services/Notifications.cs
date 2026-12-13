using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Gnisten;

/// <summary>
/// Windows notifications (toasts) via the built-in WinRT API. A normal desktop app needs an
/// app ID that Windows knows about: we register one per user, with our name and icon.
/// </summary>
internal static class Notifications
{
    private const string AppId = "Gnisten";

    [DllImport("shell32.dll", PreserveSig = false)]
    private static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);

    public static void Register()
    {
        try
        {
            SetCurrentProcessExplicitAppUserModelID(AppId);
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}");
            key.SetValue("DisplayName", "Gnisten");
            key.SetValue("IconUri", Path.Combine(AppContext.BaseDirectory, "Assets", "app.png"));
        }
        catch
        {
            // Without registration Windows may drop our toasts; the island still flashes and plays a sound.
        }
    }

    /// <summary>Shows a toast. Returns false if Windows refused it.</summary>
    public static bool Show(string title, string message)
    {
        try
        {
            var xml = new XmlDocument();
            xml.LoadXml($"""
                <toast>
                  <visual>
                    <binding template="ToastGeneric">
                      <text>{SecurityElement.Escape(title)}</text>
                      <text>{SecurityElement.Escape(message)}</text>
                    </binding>
                  </visual>
                  <audio src="ms-winsoundevent:Notification.Reminder"/>
                </toast>
                """);
            ToastNotificationManager.CreateToastNotifier(AppId).Show(new ToastNotification(xml));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
