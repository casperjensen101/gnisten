using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Gnisten.Audio;

/// <summary>One app in the volume mixer (all of its audio sessions on the default device).</summary>
public sealed class AppAudio
{
    private static Guid _context = Guid.Empty;
    internal readonly List<ISimpleAudioVolume> Controls = [];

    public required uint ProcessId { get; init; }
    public required string Name { get; init; }
    public ImageSource? Icon { get; init; }
    public bool IsSystemSounds { get; init; }

    public float Volume
    {
        get => Controls.Count > 0 && Controls[0].GetMasterVolume(out float v) == 0 ? v : 0;
        set { foreach (var c in Controls) c.SetMasterVolume(Math.Clamp(value, 0, 1), ref _context); }
    }

    public bool Muted
    {
        get => Controls.Count > 0 && Controls[0].GetMute(out bool m) == 0 && m;
        set { foreach (var c in Controls) c.SetMute(value, ref _context); }
    }
}

/// <summary>System and per-app volume for the default playback device, via Windows' Core Audio API.</summary>
public sealed class VolumeMixer
{
    private static Guid _context = Guid.Empty;

    private readonly IMMDeviceEnumerator _enumerator = CoreAudio.CreateEnumerator();
    private readonly Dictionary<uint, (string Name, ImageSource? Icon)> _processInfo = [];
    private IAudioEndpointVolume? _endpoint;
    private IAudioSessionManager2? _sessions;
    private string? _deviceId;

    /// <summary>Re-reads the default device. Returns true if it changed.</summary>
    public bool Refresh()
    {
        try
        {
            var device = CoreAudio.GetDefaultRenderDevice(_enumerator);
            string? id = null;
            device?.GetId(out id);
            if (id == _deviceId) return false;

            _deviceId = id;
            _endpoint = device != null ? CoreAudio.Activate<IAudioEndpointVolume>(device) : null;
            _sessions = device != null ? CoreAudio.Activate<IAudioSessionManager2>(device) : null;
        }
        catch
        {
            _deviceId = null;
            _endpoint = null;
            _sessions = null;
        }
        return true;
    }

    public float MasterVolume
    {
        get => _endpoint != null && _endpoint.GetMasterVolumeLevelScalar(out float v) == 0 ? v : 0;
        set => _endpoint?.SetMasterVolumeLevelScalar(Math.Clamp(value, 0, 1), ref _context);
    }

    public bool Muted
    {
        get => _endpoint != null && _endpoint.GetMute(out bool m) == 0 && m;
        set => _endpoint?.SetMute(value, ref _context);
    }

    /// <summary>Apps with an audio session on the default device, system sounds last.</summary>
    public List<AppAudio> GetApps()
    {
        var apps = new Dictionary<uint, AppAudio>();
        if (_sessions == null || _sessions.GetSessionEnumerator(out var sessions) != 0) return [];
        sessions.GetCount(out int count);

        for (int i = 0; i < count; i++)
        {
            try
            {
                if (sessions.GetSession(i, out var session) != 0) continue;
                session.GetState(out int state);
                if (state == 2) continue; // expired

                bool system = session.IsSystemSoundsSession() == 0;
                session.GetProcessId(out uint pid);
                if (!system && pid == Environment.ProcessId) continue; // don't list the island itself
                uint key = system ? 0 : pid;

                if (!apps.TryGetValue(key, out var app))
                {
                    var info = system ? ("System sounds", null) : DescribeProcess(pid);
                    if (info is not { } found) continue; // process has exited
                    app = new AppAudio { ProcessId = key, Name = found.Item1, Icon = found.Item2, IsSystemSounds = system };
                    apps[key] = app;
                }
                app.Controls.Add((ISimpleAudioVolume)session);
            }
            catch
            {
                // Session went away while we were reading it.
            }
        }

        return apps.Values.OrderBy(a => a.IsSystemSounds).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private (string, ImageSource?)? DescribeProcess(uint pid)
    {
        if (_processInfo.TryGetValue(pid, out var cached)) return cached;

        try
        {
            using var process = Process.GetProcessById((int)pid);
            string name = process.ProcessName;
            ImageSource? icon = null;

            try
            {
                string? path = process.MainModule?.FileName;
                if (path != null)
                {
                    var description = FileVersionInfo.GetVersionInfo(path).FileDescription;
                    if (!string.IsNullOrWhiteSpace(description)) name = description.Trim();

                    using var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
                    if (ico != null)
                    {
                        var bmp = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        bmp.Freeze();
                        icon = bmp;
                    }
                }
            }
            catch
            {
                // Protected/elevated process: keep the plain process name, no icon.
            }

            var info = (name, icon);
            _processInfo[pid] = info;
            return info;
        }
        catch
        {
            return null;
        }
    }
}
