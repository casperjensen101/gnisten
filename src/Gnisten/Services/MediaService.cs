using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Gnisten;

/// <summary>
/// Reads "now playing" from Windows (the same source as the volume flyout's media controls)
/// and sends play/pause/skip commands back. Everything is raised on the UI thread.
/// </summary>
public sealed class MediaService
{
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private int _version;

    private TimeSpan _start, _position, _duration;
    private DateTimeOffset _positionAt;

    public bool HasSession => _session != null || _demo;
    private bool _demo;

    /// <summary>A made-up song instead of the real players, for screenshots (--snapshot). Not connected to Windows.</summary>
    public void UseDemo(string title, string artist, string source, BitmapSource art, TimeSpan position, TimeSpan duration)
    {
        _demo = true;
        Title = title;
        Artist = artist;
        Source = source;
        Art = art;
        IsPlaying = CanPrevious = CanNext = CanPlayPause = CanSeek = true;
        _duration = duration;
        _position = position;
        _positionAt = DateTimeOffset.Now;
        Changed?.Invoke();
    }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Source { get; private set; } = "";
    public BitmapSource? Art { get; private set; }
    public bool IsPlaying { get; private set; }
    public bool CanPrevious { get; private set; }
    public bool CanNext { get; private set; }
    public bool CanSeek { get; private set; }
    public bool CanPlayPause { get; private set; }

    /// <summary>Every app with media in Windows right now (the island shows one of them).</summary>
    public IReadOnlyList<(string Id, string Name)> Players { get; private set; } = [];

    /// <summary>The app the island is showing.</summary>
    public string? PlayerId { get; private set; }

    public event Action? Changed;

    // The player the user picked; null = follow Windows' current player.
    private string? _pinnedId;
    private IReadOnlyList<GlobalSystemMediaTransportControlsSession> _sessions = [];

    public async Task InitAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch
        {
            return; // media API unavailable; the island just shows "Nothing playing"
        }

        _manager.CurrentSessionChanged += (_, _) => _ui.InvokeAsync(OnWindowsCurrentChanged);
        _manager.SessionsChanged += (_, _) => _ui.InvokeAsync(AttachCurrent);
        AttachCurrent();
    }

    private void AttachCurrent()
    {
        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            _session.TimelinePropertiesChanged -= OnTimelineChanged;
        }

        // Name every player. Two tabs of one browser share an app id, so repeats are numbered: "Brave (2)".
        var sessions = SafeSessions();
        var ids = new List<string>();
        var players = new List<(string Id, string Name)>();
        foreach (var s in sessions)
        {
            string app = s.SourceAppUserModelId ?? "";
            int n = ids.Count(id => id.StartsWith(app + "#", StringComparison.Ordinal)) + 1;
            string name = FriendlyAppName(app);
            if (string.IsNullOrEmpty(name)) name = "Media";
            ids.Add($"{app}#{n}");
            players.Add((ids[^1], n > 1 ? $"{name} ({n})" : name));
        }
        Players = players;
        _sessions = sessions;

        // Stay on the picked player while it exists; otherwise follow Windows.
        int pinned = _pinnedId == null ? -1 : ids.IndexOf(_pinnedId);
        if (pinned < 0) _pinnedId = null;
        _session = pinned >= 0 ? sessions[pinned] : _manager?.GetCurrentSession();

        // Which entry is showing (for Windows' own pick, the first player from that app).
        PlayerId = pinned >= 0 ? _pinnedId
            : _session == null ? null
            : ids.FirstOrDefault(id => id.StartsWith((_session.SourceAppUserModelId ?? "") + "#", StringComparison.Ordinal));

        if (_session != null)
        {
            _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _session.PlaybackInfoChanged += OnPlaybackInfoChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }

        RefreshPlayback();
        RefreshTimeline();
        _ = RefreshPropertiesAsync();
    }

    /// <summary>Show a different player (when several apps have media).</summary>
    public void SelectPlayer(string id)
    {
        _pinnedId = id;
        AttachCurrent();
    }

    /// <summary>One entry in the player picker.</summary>
    public sealed record PlayerInfo(string Id, string App, string Title, string Artist, bool IsPlaying, BitmapSource? Art);

    /// <summary>Song, play state and cover of every player, for the picker.</summary>
    public async Task<List<PlayerInfo>> GetPlayersAsync()
    {
        var sessions = _sessions;
        var players = Players;
        var result = new List<PlayerInfo>();
        for (int i = 0; i < sessions.Count && i < players.Count; i++)
        {
            string title = "", artist = "";
            bool playing = false;
            BitmapSource? art = null;
            try
            {
                var s = sessions[i];
                playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var props = await s.TryGetMediaPropertiesAsync();
                title = props.Title ?? "";
                artist = !string.IsNullOrEmpty(props.Artist) ? props.Artist : props.AlbumArtist ?? "";
                if (props.Thumbnail != null) art = await LoadArtAsync(props.Thumbnail);
            }
            catch
            {
                // That app may have just closed; list it with what we have.
            }
            result.Add(new PlayerInfo(players[i].Id, players[i].Name, title, artist, playing, art));
        }
        return result;
    }

    // Windows moved to another player (usually because it started playing). If the user's pick
    // is paused, follow Windows instead of sticking to a silent player.
    private void OnWindowsCurrentChanged()
    {
        if (_pinnedId != null && !IsPlaying) _pinnedId = null;
        AttachCurrent();
    }

    private IReadOnlyList<GlobalSystemMediaTransportControlsSession> SafeSessions()
    {
        try { return _manager?.GetSessions().ToList() ?? []; }
        catch { return []; }
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
        => _ui.InvokeAsync(() => _ = RefreshPropertiesAsync());

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
        => _ui.InvokeAsync(() => { RefreshPlayback(); Changed?.Invoke(); });

    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e)
        => _ui.InvokeAsync(() => { RefreshTimeline(); Changed?.Invoke(); });

    private async Task RefreshPropertiesAsync()
    {
        int version = ++_version;
        var session = _session;

        if (session == null)
        {
            Title = Artist = Source = "";
            Art = null;
            Changed?.Invoke();
            return;
        }

        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            if (version != _version) return;

            var art = props.Thumbnail != null ? await LoadArtAsync(props.Thumbnail) : null;
            if (version != _version) return;

            Title = props.Title ?? "";
            Artist = !string.IsNullOrEmpty(props.Artist) ? props.Artist : props.AlbumArtist ?? "";
            Source = FriendlyAppName(session.SourceAppUserModelId);
            Art = art;
        }
        catch
        {
            // The app may have closed while we were reading; keep what we had.
        }

        Changed?.Invoke();
    }

    private void RefreshPlayback()
    {
        // Re-base the estimated position whenever play state changes, because many apps
        // don't send a fresh timeline update when they resume.
        _position = GetTimeline().Position;
        _positionAt = DateTimeOffset.Now;

        var info = _session?.GetPlaybackInfo();
        IsPlaying = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        var c = info?.Controls;
        CanPrevious = c?.IsPreviousEnabled ?? false;
        CanNext = c?.IsNextEnabled ?? false;
        CanPlayPause = c != null && (c.IsPlayPauseToggleEnabled || c.IsPlayEnabled || c.IsPauseEnabled);
        CanSeek = c?.IsPlaybackPositionEnabled ?? false;
    }

    private void RefreshTimeline()
    {
        var t = _session?.GetTimelineProperties();
        if (t == null)
        {
            _duration = TimeSpan.Zero;
            return;
        }

        var duration = t.EndTime - t.StartTime;
        var reportedAt = t.LastUpdatedTime.Year > 2000 ? t.LastUpdatedTime : DateTimeOffset.Now;
        var reported = t.Position - t.StartTime;

        // Run like a timer: once we know where the song is, our own clock keeps counting. Apps (browsers
        // especially) send slightly-off position updates every few seconds; following each one makes the
        // progress twitch. Only a real change (a seek, a new song, a different length) re-bases the clock.
        var reportedNow = reported + (IsPlaying ? DateTimeOffset.Now - reportedAt : TimeSpan.Zero);
        bool sameSong = Math.Abs((duration - _duration).TotalSeconds) < 1;
        if (sameSong && _duration > TimeSpan.Zero && Math.Abs((reportedNow - GetTimeline().Position).TotalSeconds) < 2)
        {
            _start = t.StartTime;
            return;
        }

        _start = t.StartTime;
        _duration = duration;
        _position = reported;
        _positionAt = reportedAt;
    }

    /// <summary>Current position (estimated between updates) and track length. Length is zero when unknown.</summary>
    public (TimeSpan Position, TimeSpan Duration) GetTimeline()
    {
        if (_duration <= TimeSpan.Zero) return (TimeSpan.Zero, TimeSpan.Zero);

        var pos = _position;
        if (IsPlaying) pos += DateTimeOffset.Now - _positionAt;
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        if (pos > _duration) pos = _duration;
        return (pos, _duration);
    }

    public async void TogglePlayPause()
    {
        try { if (_session != null) await _session.TryTogglePlayPauseAsync(); } catch { }
    }

    public async void Previous()
    {
        try { if (_session != null) await _session.TrySkipPreviousAsync(); } catch { }
    }

    public async void Next()
    {
        try { if (_session != null) await _session.TrySkipNextAsync(); } catch { }
    }

    /// <summary>Jumps to <paramref name="position"/> in the current track (when the app allows it).</summary>
    public async void Seek(TimeSpan position)
    {
        if (_session == null || !CanSeek || _duration <= TimeSpan.Zero) return;
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (position > _duration) position = _duration;

        // Show the new position straight away; the app confirms with a timeline update.
        _position = position;
        _positionAt = DateTimeOffset.Now;

        try { await _session.TryChangePlaybackPositionAsync((_start + position).Ticks); } catch { }
    }

    private static async Task<BitmapSource?> LoadArtAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var winStream = await reference.OpenReadAsync();
            using var netStream = winStream.AsStreamForRead();
            var buffer = new MemoryStream();
            await netStream.CopyToAsync(buffer);
            buffer.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 160;
            bmp.StreamSource = buffer;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static string FriendlyAppName(string id)
    {
        if (string.IsNullOrEmpty(id)) return "";

        var name = id;
        int bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];

        return name.ToLowerInvariant() switch
        {
            "msedge" => "Microsoft Edge",
            "chrome" => "Google Chrome",
            "firefox" or "308046b0af4a39cb" => "Firefox",
            "spotify" => "Spotify",
            "brave" => "Brave",
            "opera" => "Opera",
            "vlc" => "VLC",
            "microsoft.zunemusic" or "microsoft.zunevideo" => "Media Player",
            "app" => "",
            _ => name,
        };
    }
}
