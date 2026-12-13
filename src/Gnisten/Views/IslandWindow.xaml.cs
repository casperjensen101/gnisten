using System.Diagnostics;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Gnisten.Audio;
using Gnisten.Widgets;

namespace Gnisten;

public partial class IslandWindow : Window
{
    // Collapsed pill metrics; set by ApplyPillSize (Small / Medium / Large). Width is sized to the content.
    private double _compactH = 32, _compactPadding = 14, _compactGap = 10;
    private const double ExpandedW = 380, MediaPageH = 160, ExpandedRadius = 26;
    private const double WidgetChromeH = 58;  // widget page: margins + header row above the widget
    private const double MaxExpandedH = 230;  // must match PillContent.Height in the XAML
    // Headroom for the spring overshoot and the glow; the window starts at the very top of the screen.
    private const double CanvasH = FloatGap + MaxExpandedH + 30;
    private const double FloatGap = 8; // the gap above the pill when floating
    private PillDock _dock = PillDock.Floating;
    /// <summary>How far below the top of the screen the pill sits: a gap when floating, none when attached.</summary>
    private double TopOffset => _dock == PillDock.Attached ? 0 : FloatGap;
    private const double AnimMs = 340;

    private readonly MediaService _media = new();
    private readonly PlayersWidget _playersWidget; // the player picker; opened from the chip, not the toolbar
    private readonly AudioSpectrum _spectrum = new();

    private readonly TimerWidget _timerWidget = new();
    private readonly SoundWidget _soundWidget = new();
    private readonly StatsWidget _statsWidget = new();
    private readonly NotesWidget _notesWidget = new();
    private readonly ShelfWidget _shelfWidget = new();
    private readonly ClipboardWidget _clipboardWidget = new();
    private readonly LaunchWidget _launchWidget = new();
    private readonly ColorWidget _colorWidget = new();
    private readonly VolumeMixer _mixer = new();
    private readonly IIslandWidget[] _allWidgets;
    private readonly SettingsWidget _settingsWidget;
    public IReadOnlyList<IIslandWidget> AllWidgets => _allWidgets;
    private List<IIslandWidget> _widgets = []; // shown in the toolbar, in the user's order
    private IIslandWidget? _openWidget;

    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _visualizerTick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer _collapseDelay = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _expandDelay = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private int _quickTicks;
    private readonly DispatcherTimer _volumeWatch = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private readonly float[] _bandTargets = new float[AudioSpectrum.BandCount];
    private readonly double[] _bandLevels = new double[AudioSpectrum.BandCount];
    private readonly ScaleTransform[] _bars;

    private IntPtr _hwnd;
    private bool _expanded, _animating;
    private double _curW = 116, _curH = 32, _fromW, _fromH, _toW = 116, _toH = 32;
    private long _animStart;
    private DateTime _holdOpenUntil, _mouseLeftAt, _lastAudibleAt, _barsWantedAt;
    private static readonly TimeSpan BarsHideDelay = TimeSpan.FromSeconds(3);

    /// <summary>Keep the island expanded (start with --pin-open); handy when working on the design.</summary>
    public bool PinOpen { get; init; }

    /// <summary>Hidden from the tray menu. Independent of the automatic fullscreen hiding.</summary>
    public bool UserHidden
    {
        get => _userHidden;
        set { _userHidden = value; UpdateVisibility(); }
    }

    private bool _userHidden, _fullscreenActive, _shown = true;

    /// <summary>Widget to show at startup (start with --widget timer|sound); also for design work.</summary>
    public string? StartWidget { get; init; }

    /// <summary>Start a short timer at launch (--test-timer 5) to try the finish alert and notification.</summary>
    public int TestTimerSeconds { get; init; }

    /// <summary>Developer: show the pill's volume level (--test-volume) or song popup (--test-popup) at launch, held for screenshots.</summary>
    public string? TestPopup { get; init; }
    /// <summary>Move to this screen (1 = first) after start, the same way following the mouse does (--test-screen 2).</summary>
    public int TestScreen { get; init; }
    /// <summary>Save screenshots for the README into this folder, then quit (--snapshot <folder>).</summary>
    public string? SnapshotDir { get; init; }

    public IslandWindow()
    {
        // Colour taken from the cover art; drives the visualizer bars and progress bar.
        SetMediaColor(((SolidColorBrush)Application.Current.Resources["AccentBrush"]).Color);

        InitializeComponent();
        _bars = [Bar1, Bar2, Bar3, Bar4];

        // Widgets on the right of the expanded island. Add new ones here.
        _allWidgets = [_timerWidget, _soundWidget, _statsWidget, _notesWidget, _shelfWidget, _clipboardWidget, _launchWidget, _colorWidget];
        _playersWidget = new PlayersWidget(_media);
        _settingsWidget = new SettingsWidget(_allWidgets);
        _clipboardWidget.Copied += OnCopied;
        _launchWidget.Launched += () => { if (!PinOpen) SetExpanded(false); };
        _colorWidget.PickStarting += () => { if (!PinOpen) SetExpanded(false); };
        _colorWidget.Picked += OnColorPicked;
        _playersWidget.Picked += OnPlayerPicked;
        ApplySettings();
        Settings.Changed += OnSettingsChanged;

        SourceInitialized += OnSourceInitialized;
        // Re-place after a scale change (moving to a screen at another %) and when screens change (plugged in, resized).
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(PlaceWindow, DispatcherPriority.Background);
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        Closed += (_, _) => SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        Loaded += OnLoaded;
        Closed += OnClosed;
        PreviewKeyDown += OnIslandKeyDown;

        // Hovering opens the island after a short pause. Scrolling in that pause changes the
        // volume instead, and the pill stays small until the mouse leaves (or you click it).
        Root.MouseEnter += (_, _) =>
        {
            _collapseDelay.Stop();
            if (_shrunk) UpdateCompact(); // grow back from the line straight away
            if (_expanded) return;
            _scrolledOnPill = false;
            if (_scrollForVolume) _expandDelay.Start();
            else SetExpanded(true);
        };
        Root.MouseLeave += (_, _) =>
        {
            _expandDelay.Stop();
            _scrolledOnPill = false;
            _mouseLeftAt = DateTime.Now;
            _collapseDelay.Start();
        };
        _expandDelay.Tick += (_, _) =>
        {
            _expandDelay.Stop();
            if (Root.IsMouseOver && !_scrolledOnPill) SetExpanded(true);
        };
        // On the closed pill a press starts a possible swipe; letting go without one is a click (opens it).
        Root.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _expandDelay.Stop();
            if (_expanded) return;
            _swipeStart = e.GetPosition(this);
            _swiping = true;
            _swiped = false;
            Root.CaptureMouse();
            e.Handled = true;
        };
        Root.PreviewMouseMove += (_, e) => { if (_swiping && !_swiped) CheckSwipe(e.GetPosition(this)); };
        Root.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!_swiping) return;
            _swiping = false;
            Root.ReleaseMouseCapture();
            if (!_swiped && !_expanded) SetExpanded(true);
            e.Handled = true;
        };
        Root.LostMouseCapture += (_, _) => _swiping = false;

        // Files dragged onto the island open the Shelf, ready to drop.
        Root.AllowDrop = true;
        Root.DragEnter += OnFileDragOver;
        Root.DragOver += OnFileDragOver;
        Root.Drop += OnFileDrop;
        Root.DragLeave += OnFileDragLeave;
        _collapseDelay.Tick += (_, _) =>
        {
            _collapseDelay.Stop();
            if (!PinOpen && !Root.IsMouseOver && !IsActive && !_seeking && !DraggingFiles && DateTime.Now >= _holdOpenUntil) SetExpanded(false);
        };

        // While typing (Notes), stay open until focus moves to another app.
        Deactivated += (_, _) => { _mouseLeftAt = DateTime.Now; _collapseDelay.Start(); };

        _tick.Tick += (_, _) => OnTick();
        _visualizerTick.Tick += (_, _) => { UpdateVisualizer(); UpdateClickThrough(); };
        _volumeWatch.Tick += (_, _) => WatchVolume();
        _timerWidget.Finished += OnTimerFinished;
        _timerWidget.Changed += OnTimerChanged;
        _media.Changed += UpdateMedia;
        _mediaGoneCheck.Tick += (_, _) => { _mediaGoneCheck.Stop(); UpdateMedia(); };

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    // ---- Window setup ----

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd).AddHook(WndProc);
        Native.MakeToolWindow(_hwnd);
        Native.AddClipboardFormatListener(_hwnd); // for the Clipboard widget
        Hotkeys.Attach(_hwnd); // keyboard shortcuts from anywhere (WM_HOTKEY below)
        PlaceWindow();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        PlaceWindow();
        ApplyPillSize(animate: false);
        UpdateMedia();
        CompactClock.Text = DateTime.Now.ToString("t");
        _curW = _toW = CompactWidth;
        _curH = _toH = _compactH;
        ApplyPillShape(_curW, _curH);
        UpdateCompact();

        _tick.Start();
        _visualizerTick.Start();
        _volumeWatch.Start();
        _spectrum.Start();

        OpenWidget(_allWidgets.Append<IIslandWidget>(_settingsWidget).FirstOrDefault(w => string.Equals(w.Title, StartWidget, StringComparison.OrdinalIgnoreCase)));
        if (PinOpen) SetExpanded(true);
        if (TestTimerSeconds > 0)
        {
            _timerWidget.Timer.Start(TimeSpan.FromSeconds(TestTimerSeconds));
            _timerWidget.Refresh();
            UpdateCompact();
        }
        if (SnapshotDir != null) { await TakeSnapshotsAsync(SnapshotDir); return; }
        await _media.InitAsync();
        if (TestPopup == "volume") { _mixer.Refresh(); ShowVolumeLevel(_mixer.MasterVolume); _volumeShowUntil = DateTime.Now.AddSeconds(30); UpdateCompact(); }
        if (TestPopup == "song") { _songShowUntil = DateTime.Now.AddSeconds(30); UpdateCompact(); }
        if (TestPopup == "copied") { OnCopied("Test text you just copied to the clipboard", null); _noticeShowUntil = DateTime.Now.AddSeconds(30); }
        if (TestPopup == "drop") { _dropHighlight = true; _canShelf = _canLaunch = true; SetExpanded(true); OpenWidget(null); ShowDropChooser(true); _dropTarget = DropTarget.Launch; PaintDropZones(); }
        if (TestScreen > 0 && Native.MonitorByIndex(TestScreen - 1) is IntPtr testMonitor && testMonitor != IntPtr.Zero)
        {
            await Task.Delay(1500);
            MoveToScreen(testMonitor);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        Settings.Changed -= OnSettingsChanged;
        _spectrum.Dispose();
        if (_hwnd != IntPtr.Zero) Native.RemoveClipboardFormatListener(_hwnd);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Never steal focus from the app you're using, except to type into a widget that needs it.
        if (msg == Native.WM_MOUSEACTIVATE && !KeyboardWanted)
        {
            handled = true;
            return new IntPtr(Native.MA_NOACTIVATE);
        }

        if (msg == Native.WM_CLIPBOARDUPDATE) _clipboardWidget.OnClipboardChanged();
        if (msg == Hotkeys.WM_HOTKEY && Hotkeys.FromId(wParam.ToInt32()) is HotkeyAction action)
        {
            OnHotkey(action);
            handled = true;
            return IntPtr.Zero;
        }

        // Two-finger sideways swipe on a touchpad (horizontal scroll) counts as a swipe left or right.
        if (msg == WM_MOUSEHWHEEL && OnSideScroll((short)((wParam.ToInt64() >> 16) & 0xFFFF)))
        {
            handled = true;
            return IntPtr.Zero;
        }

        // Scroll wheel: read it here rather than through WPF, because the island never has focus
        // and WPF only reports the wheel reliably to the focused window.
        if (msg == WM_MOUSEWHEEL && OnWheel((short)((wParam.ToInt64() >> 16) & 0xFFFF)))
        {
            handled = true;
            return IntPtr.Zero;
        }
        return IntPtr.Zero;
    }

    private bool KeyboardWanted => _expanded && (_openWidget?.NeedsKeyboard == true || _openedByKey);

    /// <summary>Lets the island take keyboard focus only while a typing widget is open.</summary>
    private void UpdateKeyboardMode()
    {
        if (_hwnd != IntPtr.Zero) Native.SetNoActivate(_hwnd, !KeyboardWanted);
    }

    // Picks up accent colour changes.
    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            Theme.Apply(Application.Current.Resources);
            _artForColor = null; // re-pick, so the no-art fallback follows the new accent
            UpdateMediaColor();
        });

    // ---- Shrink to a line over maximised windows ----

    private const double LineW = 96, LineH = 5;
    private ShrinkMode _shrinkMode = ShrinkMode.AnyWindow;
    private bool _windowUnder, _shrunk;

    /// <summary>Whether something should make the pill shrink right now, per the Settings choice.</summary>
    private bool CheckWindowUnder()
    {
        if (_hwnd == IntPtr.Zero) return false;
        switch (_shrinkMode)
        {
            case ShrinkMode.Maximized:
                return Native.IsMaximizedAppOnOwnScreen(_hwnd);
            case ShrinkMode.AnyWindow:
                // The area the full pill would cover (not the line), so it doesn't flip back and forth.
                var dpi = VisualTreeHelper.GetDpi(this);
                var centre = Pill.PointToScreen(new Point(Pill.ActualWidth / 2, 0));
                double halfW = CompactWidth / 2 * dpi.DpiScaleX;
                int bottom = (int)Math.Ceiling((TopOffset + _compactH) * dpi.DpiScaleY);
                return Native.IsWindowUnder(_hwnd, (int)(centre.X - halfW), 0, (int)(centre.X + halfW), bottom);
            default:
                return false;
        }
    }

    /// <summary>
    /// Over a maximised window the pill becomes a thin line hugging the top edge (still showing progress
    /// in the cover colour), so browser tabs below stay clickable. Hovering it grows the pill back.
    /// </summary>
    private void SetShrunk(bool shrunk)
    {
        if (shrunk == _shrunk) return;
        _shrunk = shrunk;

        CompactContent.BeginAnimation(OpacityProperty, new DoubleAnimation(shrunk ? 0 : 1, TimeSpan.FromMilliseconds(shrunk ? 120 : 220))
        {
            BeginTime = TimeSpan.FromMilliseconds(shrunk ? 0 : 120),
        });
        if (_movingScreens) return; // the screen move slides the pill itself, and lands it where this says
        EnsureRootTransform();
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(shrunk ? -TopOffset : 0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    // ---- Swipes on the closed pill ----

    private const double SwipeDistance = 18, SwipeUpDistance = 10; // the pill is near the top edge, so up has less room
    private Point _swipeStart;
    private bool _swiping, _swiped;
    private readonly TranslateTransform _nudge = new();

    /// <summary>Fires a swipe once the press has moved far enough, clearly along one axis.</summary>
    private void CheckSwipe(Point at)
    {
        double dx = at.X - _swipeStart.X, dy = at.Y - _swipeStart.Y;
        double ax = Math.Abs(dx), ay = Math.Abs(dy);
        SwipeDirection? direction = null;
        if (ax >= SwipeDistance && ax > ay * 1.5) direction = dx < 0 ? SwipeDirection.Left : SwipeDirection.Right;
        else if (ay > ax * 1.5 && (dy >= SwipeDistance || dy <= -SwipeUpDistance)) direction = dy < 0 ? SwipeDirection.Up : SwipeDirection.Down;
        if (direction is not SwipeDirection d) return;

        _swiped = true;
        RunSwipe(d);
    }

    private void RunSwipe(SwipeDirection direction)
    {
        var action = Settings.GetSwipe(direction);
        if (action == SwipeAction.None) return;
        Nudge(direction);

        switch (action)
        {
            case SwipeAction.PlayPause: _media.TogglePlayPause(); break;
            case SwipeAction.NextTrack: _media.Next(); break;
            case SwipeAction.PreviousTrack: _media.Previous(); break;
            case SwipeAction.VolumeUp: ChangeVolume(+0.1f); break;
            case SwipeAction.VolumeDown: ChangeVolume(-0.1f); break;
            case SwipeAction.Mute:
                _mixer.Refresh();
                _mixer.Muted = !_mixer.Muted;
                ShowVolumeLevel(_mixer.MasterVolume);
                break;
            case SwipeAction.OpenIsland: SetExpanded(true); break;
            case SwipeAction.OpenTimer: OpenFromSwipe(_timerWidget); break;
            case SwipeAction.OpenSound: OpenFromSwipe(_soundWidget); break;
            case SwipeAction.OpenSystem: OpenFromSwipe(_statsWidget); break;
            case SwipeAction.OpenNotes: OpenFromSwipe(_notesWidget); break;
            case SwipeAction.DoNotDisturb: SystemToggles.DoNotDisturb = SystemToggles.DoNotDisturb != true; break;
            case SwipeAction.DarkMode:
                bool dark = SystemToggles.DarkMode != true;
                Task.Run(() => SystemToggles.DarkMode = dark);
                break;
            case SwipeAction.OpenSettings: ((App)Application.Current).ShowSettings(); break;
        }
    }

    private void ChangeVolume(float by)
    {
        _mixer.Refresh();
        float volume = Math.Clamp(_mixer.MasterVolume + by, 0, 1);
        _mixer.MasterVolume = volume;
        if (by > 0 && _mixer.Muted) _mixer.Muted = false;
        ShowVolumeLevel(volume);
    }

    private void OpenFromSwipe(IIslandWidget widget)
    {
        SetExpanded(true);
        OpenWidget(widget);
    }

    /// <summary>Feedback: the pill gives a small bump in the swipe's direction and a quick flash.</summary>
    private void Nudge(SwipeDirection direction)
    {
        EnsureRootTransform();
        var (x, y) = direction switch
        {
            SwipeDirection.Left => (-8.0, 0.0),
            SwipeDirection.Right => (8.0, 0.0),
            SwipeDirection.Up => (0.0, -4.0),
            _ => (0.0, 6.0),
        };
        _nudge.BeginAnimation(TranslateTransform.XProperty, Bump(x));
        _nudge.BeginAnimation(TranslateTransform.YProperty, Bump(y));

        var flash = new DoubleAnimationUsingKeyFrames();
        flash.KeyFrames.Add(new LinearDoubleKeyFrame(0.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60))));
        flash.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400))));
        Flash.BeginAnimation(OpacityProperty, flash);
    }

    private static DoubleAnimationUsingKeyFrames Bump(double to)
    {
        var bump = new DoubleAnimationUsingKeyFrames();
        bump.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        bump.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 }));
        return bump;
    }

    /// <summary>Root is scaled by the song-change bounce, then moved by two offsets: the position slide / shrink lift, and the swipe bump.</summary>
    private void EnsureRootTransform()
    {
        if (Root.RenderTransform is TransformGroup) return;
        Root.RenderTransform = new TransformGroup { Children = { _thump, _bounce, _slide, _nudge } };
    }

    // ---- Song-change bounce (optional) ----

    private bool _songBounce = true;
    private readonly ScaleTransform _bounce = new();

    /// <summary>A small springy pop of the whole island, grown from the middle of its top edge so it never leaves the top.</summary>
    private void Bounce()
    {
        EnsureRootTransform();
        var top = Pill.TranslatePoint(new Point(Pill.ActualWidth / 2, 0), Root);
        _bounce.CenterX = top.X;
        _bounce.CenterY = top.Y;

        var pop = new DoubleAnimationUsingKeyFrames();
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.08, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(620)), new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 4 }));
        _bounce.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        _bounce.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

    // ---- Extra info on the right: date, CPU, memory, download speed, battery or volume (while no timer runs) ----

    private PillExtra _pillExtra = PillExtra.Off;
    private double _extraFont = 12, _extraGap = 10, _extraIconSize = 10;

    /// <summary>Sizes the slot with the pill. The value gets a fixed width for its widest reading,
    /// so the pill doesn't resize every second as the numbers change.</summary>
    private void ApplyExtraSize()
    {
        CompactExtra.Margin = new Thickness(_extraGap, 0, 0, 0);
        CompactExtraIcon.FontSize = _extraIconSize + 2;
        CompactExtraIcon.Margin = new Thickness(0, 0, _extraGap * 0.4, 0);
        CompactExtraText.FontSize = _extraFont;

        string widest = _pillExtra switch
        {
            PillExtra.Cpu or PillExtra.Memory or PillExtra.Battery => "100%",
            PillExtra.Volume => "100",
            PillExtra.Network => "999 KB/s",
            _ => "",
        };
        CompactExtraText.MinWidth = widest.Length == 0 ? 0 : new FormattedText(widest, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface(CompactExtraText.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            _extraFont, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip).Width;
        CompactExtraText.TextAlignment = widest.Length == 0 ? TextAlignment.Left : TextAlignment.Right;
    }

    /// <summary>Fills in the current reading. False when there's nothing to show (e.g. no battery).</summary>
    private bool UpdateExtra()
    {
        string icon, text;
        switch (_pillExtra)
        {
            case PillExtra.Date:
                icon = "\uE787"; // calendar
                text = DateTime.Now.ToString("ddd d");
                break;
            case PillExtra.Cpu:
                icon = "\uE950"; // chip
                text = $"{_statsWidget.Sampler.CpuPercent:0}%";
                break;
            case PillExtra.Memory:
                icon = "\uE964"; // memory stick
                text = $"{_statsWidget.Sampler.MemoryPercent:0}%";
                break;
            case PillExtra.Network:
                icon = "\uE896"; // download, as in the System widget
                text = StatsWidget.FormatSpeed(_statsWidget.Sampler.DownBytesPerSec);
                break;
            case PillExtra.Battery:
                var power = System.Windows.Forms.SystemInformation.PowerStatus;
                if (power.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
                    || power.BatteryLifePercent > 1) return false; // a desktop PC: nothing to show
                int percent = (int)Math.Round(power.BatteryLifePercent * 100);
                bool charging = power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
                icon = charging ? "\uE945" : char.ConvertFromUtf32(0xEBA0 + Math.Clamp(percent / 10, 0, 10)); // plug, or battery level
                text = $"{percent}%";
                break;
            case PillExtra.Volume:
                bool muted = _mixer.Muted;
                icon = muted ? "\uE74F" : "\uE767";
                text = muted ? "Off" : $"{Math.Round(_mixer.MasterVolume * 100)}";
                break;
            default:
                return false;
        }
        CompactExtraIcon.Text = icon;
        CompactExtraText.Text = text;
        return true;
    }

    // ---- "Copied" popup in the pill ----

    private DateTime _ignoreCopiesUntil;

    private void OnCopied(string preview, BitmapSource? image)
    {
        // Only while the Clipboard widget is switched on, and never over the open card.
        if (!_widgets.Contains(_clipboardWidget) || DateTime.Now < _ignoreCopiesUntil) return;
        ShowNotice("Copied", preview, image != null ? new ImageBrush(image) { Stretch = Stretch.UniformToFill } : null);
    }

    // A picked colour shows its own swatch (its hex code is copied too, which would show the plain popup).
    private void OnColorPicked(Color color)
    {
        _ignoreCopiesUntil = DateTime.Now.AddSeconds(1);
        ShowNotice("Copied", ColorWidget.Hex(color), new SolidColorBrush(color));
    }

    /// <summary>A short message in the pill: a picture (or the copy icon), a bold title and a preview.</summary>
    private void ShowNotice(string title, string text, Brush? thumb)
    {
        if (_expanded) return;
        CompactNoticeTitle.Text = title;
        CompactNoticeText.Text = text;
        CompactNoticeText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        if (thumb != null)
        {
            CompactNoticeThumb.Background = thumb;
            CompactNoticeThumb.Visibility = Visibility.Visible;
            CompactNoticeIcon.Visibility = Visibility.Collapsed;
        }
        else
        {
            CompactNoticeThumb.Visibility = Visibility.Collapsed;
            CompactNoticeIcon.Visibility = Visibility.Visible;
            CompactNoticeIcon.Text = "\uE8C8"; // copy
        }
        _noticeShowUntil = DateTime.Now + NoticeTime;
        UpdateCompact();
    }

    // ---- Dropping files on the island (the Shelf, or Launch while its page is open) ----

    private bool _dragInside, _dropHighlight;

    /// <summary>A file drag is over the island. Windows only reports a drag when the mouse moves, so this
    /// holds until the drag leaves the card, is dropped, or the mouse button is let go (Esc cancels a drag).</summary>
    private bool DraggingFiles => _dragInside;

    private enum DropTarget { None, Shelf, Launch }
    private DropTarget _dropTarget;
    private bool _canShelf, _canLaunch;

    private void OnFileDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        // Files can go to either; links (from a browser) only to Launch. Hidden widgets take nothing.
        if (!_dropHighlight)
        {
            _canShelf = e.Data.GetDataPresent(DataFormats.FileDrop) && _widgets.Contains(_shelfWidget);
            _canLaunch = LaunchWidget.CanAccept(e.Data) && _widgets.Contains(_launchWidget);
        }
        if (!_canShelf && !_canLaunch)
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        _dragInside = true;

        if (!_dropHighlight)
        {
            _dropHighlight = true;
            _collapseDelay.Stop();
            _expandDelay.Stop();
            if (!_expanded) SetExpanded(true);
            OpenWidget(null);
            ShowDropChooser(true);
        }

        // Which zone the pointer is over (with only one available, the whole card is that zone).
        var target = !_canShelf ? DropTarget.Launch
                   : !_canLaunch ? DropTarget.Shelf
                   : e.GetPosition(LaunchZone).X >= -5 ? DropTarget.Launch : DropTarget.Shelf;
        if (target != _dropTarget) { _dropTarget = target; PaintDropZones(); }

        // Only a path or link is kept; the file stays where it is. Link when the source allows it, else Copy
        // (browsers only offer Copy; asking for an effect the source doesn't allow blocks the drop).
        e.Effects = e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link
                  : e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : e.AllowedEffects;
    }

    private void ShowDropChooser(bool show)
    {
        DropChooser.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DropChooser.Height = MediaPageH; // the card is at the player's height while choosing
        Toolbar.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (!show) { _dropTarget = DropTarget.None; return; }

        ShelfZone.Visibility = _widgets.Contains(_shelfWidget) ? Visibility.Visible : Visibility.Collapsed;
        LaunchZone.Visibility = _widgets.Contains(_launchWidget) ? Visibility.Visible : Visibility.Collapsed;
        ShelfZoneHint.Text = _canShelf ? "Keep it handy for later" : "Files only";
        // Only one zone: it takes the whole card.
        bool both = ShelfZone.Visibility == Visibility.Visible && LaunchZone.Visibility == Visibility.Visible;
        Grid.SetColumnSpan(ShelfZone, both ? 1 : 3);
        Grid.SetColumn(LaunchZone, both ? 2 : 0);
        Grid.SetColumnSpan(LaunchZone, both ? 1 : 3);
        PaintDropZones();
    }

    private void PaintDropZones()
    {
        Paint(ShelfZone, ShelfZoneIcon, ShelfZoneTitle, _dropTarget == DropTarget.Shelf, _canShelf);
        Paint(LaunchZone, LaunchZoneIcon, LaunchZoneTitle, _dropTarget == DropTarget.Launch, _canLaunch);

        static void Paint(Border zone, TextBlock icon, TextBlock title, bool active, bool usable)
        {
            zone.SetResourceReference(Border.BorderBrushProperty, active ? "MediaAccent" : "ControlStroke");
            zone.SetResourceReference(Border.BackgroundProperty, active ? "SubtleHover" : "SubtleFill");
            icon.SetResourceReference(TextBlock.ForegroundProperty, active ? "MediaAccent" : "TextSecondary");
            title.SetResourceReference(TextBlock.ForegroundProperty, active ? "TextPrimary" : "TextSecondary");
            zone.Opacity = usable ? 1 : 0.4;
        }
    }

    // DragLeave also fires when moving between parts of the card, so check where the pointer really is.
    private void OnFileDragLeave(object sender, DragEventArgs e)
    {
        if (!_dragInside || PointerOnPill()) return;
        _dragInside = false;
        EndFileDrag();
    }

    private bool PointerOnPill()
    {
        var p = Pill.PointFromScreen(Native.CursorPosition());
        return p.X >= 0 && p.Y >= -TopOffset && p.X <= Pill.ActualWidth && p.Y <= Pill.ActualHeight;
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var target = _dropTarget;
        _dragInside = false;
        EndFileDrag();
        // Show where it went (the card stays open while the mouse is on it).
        if (target == DropTarget.Launch) { _launchWidget.AddFrom(e.Data); OpenWidget(_launchWidget); }
        else if (target == DropTarget.Shelf && e.Data.GetData(DataFormats.FileDrop) is string[] paths) { _shelfWidget.Add(paths); OpenWidget(_shelfWidget); }
    }

    /// <summary>The drag ended or left: drop the highlight, and close again if the mouse isn't on the island.</summary>
    private void EndFileDrag()
    {
        _dropHighlight = false;
        ShowDropChooser(false);
        FitExpandedHeight();
        _collapseDelay.Start();
    }

    // ---- Glow in the cover's colour while music plays ----

    private bool _glowEnabled = true, _glowOn, _clickThrough;
    private PillProgressStyle _pillProgress = PillProgressStyle.Fill;
    private const double GlowStrength = 0.7;

    // ---- Glow pulsing with the music (optional) ----
    // The glow's fade animation runs to 1; its strength is set by an opacity mask instead, so it can
    // follow the beat: 0.7 when quiet (the normal glow), up to 1 on a beat, and a few pixels wider.
    private bool _glowPulse; private PulseStrength _pulseStrength = PulseStrength.Medium; private double _bassAverage;
    private double _pulse;
    private readonly SolidColorBrush _glowMask = new(Colors.Black) { Opacity = GlowStrength };
    private readonly ScaleTransform _glowScale = new();

    private void UpdateGlowPulse(bool playing)
    {
        if (Glow.OpacityMask == null)
        {
            Glow.OpacityMask = _glowMask;
            Glow.RenderTransform = _glowScale;
            Glow.RenderTransformOrigin = new Point(0.5, 0.3);
        }
        // It pulses on kicks: how far the bass jumps above its own recent average. So it works on quiet
        // songs and on loud music that keeps the bass near the top all the time (techno) alike.
        double rawBass = playing ? _bandTargets[0] : 0; // unsmoothed, so a kick isn't blurred
        _bassAverage = _bassAverage * 0.92 + rawBass * 0.08; // about the last half second
        double kick = Math.Clamp((rawBass - _bassAverage) * 4, 0, 1);

        // The strength only sets how big a pulse is: dimmer between kicks, brighter and wider on one,
        // a little punchier in timing. Quick rise, slower fall, so it breathes instead of flickering.
        var (rest, size, spreadX, spreadY, rise, fall) = _pulseStrength switch
        {
            PulseStrength.Subtle => (0.8, 0.6, 7.0, 4.0, 0.5, 0.86),
            PulseStrength.Strong => (0.45, 1.0, 26.0, 14.0, 0.7, 0.78),
            _ => (0.65, 0.8, 14.0, 8.0, 0.6, 0.82),
        };
        double target = _glowPulse && _glowOn ? kick * size : 0;
        _pulse = target > _pulse ? _pulse + (target - _pulse) * rise : _pulse * fall + target * (1 - fall);
        _glowMask.Opacity = _glowPulse ? rest + (1 - rest) * _pulse : GlowStrength;
        _glowScale.ScaleX = 1 + spreadX * _pulse / Math.Max(1, Glow.Width);
        _glowScale.ScaleY = 1 + spreadY * _pulse / Math.Max(1, Glow.Height);
        UpdateThump();
    }

    /// <summary>Strong only: the closed pill kicks out a little on every kick, like a speaker cone,
    /// grown from its top edge so it stays flush with the top of the screen.</summary>
    private readonly ScaleTransform _thump = new();
    private void UpdateThump()
    {
        bool on = _glowPulse && _glowOn && _pulseStrength == PulseStrength.Strong && !_expanded;
        double scale = on ? 1 + 0.06 * _pulse : 1;
        if (Math.Abs(_thump.ScaleX - scale) < 0.0005) return;
        EnsureRootTransform();
        var top = Pill.TranslatePoint(new Point(Pill.ActualWidth / 2, 0), Root);
        _thump.CenterX = top.X;
        _thump.CenterY = top.Y;
        _thump.ScaleX = _thump.ScaleY = scale;
    }

    /// <summary>Fades the glow in while music plays (same timing as the visualizer) and out when it stops.</summary>
    private void UpdateGlow(bool playing)
    {
        bool on = _glowEnabled && playing;
        if (on == _glowOn) return;
        _glowOn = on;
        Glow.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 700 : 500)));
    }

    /// <summary>
    /// The glow is see-through, but Windows would still give its pixels the mouse, blocking clicks just
    /// around the pill (e.g. on browser tabs). So while the glow shows, the window lets the mouse pass
    /// through everywhere except over the pill itself.
    /// </summary>
    private void UpdateClickThrough()
    {
        bool want = false;
        if (_hwnd != IntPtr.Zero && Glow.Opacity > 0 && _shown && Mouse.Captured == null && !_seeking && !IsActive)
        {
            var cursor = Native.CursorPosition();
            var topLeft = Pill.PointToScreen(new Point(0, 0));
            var bottomRight = Pill.PointToScreen(new Point(Pill.ActualWidth, Pill.ActualHeight));
            bool overPill = cursor.X >= topLeft.X && cursor.X <= bottomRight.X && cursor.Y >= topLeft.Y && cursor.Y <= bottomRight.Y;
            want = !overPill;
        }
        if (want == _clickThrough) return;
        _clickThrough = want;
        Native.SetClickThrough(_hwnd, want);
    }

    // ---- Colour from the cover art ----

    // Styles freeze the brushes they use, so the colour is faded by swapping in a new brush per frame.
    private Color _mediaColor, _fadeFrom, _fadeTo;
    private long _fadeStart;
    private bool _fading;
    private BitmapSource? _artForColor;

    private void SetMediaColor(Color color)
    {
        _mediaColor = color;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Application.Current.Resources["MediaAccent"] = brush;

        // Inside the island, the accent itself follows the cover too: timer, buttons, sliders, toggles.
        // (The app-wide AccentBrush stays the Windows accent; it's the fallback when nothing plays.)
        Resources["AccentBrush"] = brush;
    }

    // ---- Cover-colour background (optional) ----

    private bool _coverBackground;

    /// <summary>Shows the cover's colour (darkened) behind the island when the option is on and a song has art.
    /// The colour itself is MediaAccent, which already fades between songs.</summary>
    private void UpdateCoverBackdrop()
    {
        bool on = _coverBackground && _media.HasSession && _media.Art != null;
        CoverBackdrop.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateMediaColor()
    {
        var art = _media.HasSession ? _media.Art : null;
        if (art == _artForColor && art != null) return;
        _artForColor = art;

        _fadeTo = (art != null ? ArtColor.From(art) : null)
                  ?? ((SolidColorBrush)Application.Current.Resources["AccentBrush"]).Color;
        _fadeFrom = _mediaColor;
        _fadeStart = Stopwatch.GetTimestamp();
        if (!_fading)
        {
            _fading = true;
            CompositionTarget.Rendering += OnColorFade;
        }
    }

    private void OnColorFade(object? sender, EventArgs e)
    {
        double t = Math.Min(1, Stopwatch.GetElapsedTime(_fadeStart).TotalMilliseconds / 500);
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        SetMediaColor(Color.FromRgb(Mix(_fadeFrom.R, _fadeTo.R), Mix(_fadeFrom.G, _fadeTo.G), Mix(_fadeFrom.B, _fadeTo.B)));

        if (t >= 1)
        {
            CompositionTarget.Rendering -= OnColorFade;
            _fading = false;
        }
    }

    // ---- Screenshots for the README (--snapshot <folder>) ----

    /// <summary>Saves the pill and card as transparent PNGs, with a made-up song (no real album art), then quits.
    /// Only changes this run's state, never the saved settings.</summary>
    private async Task TakeSnapshotsAsync(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        _holdOpenUntil = DateTime.Now.AddMinutes(5);           // stays open without the mouse
        _shrinkMode = ShrinkMode.Off;                           // not a thin line over the windows behind
        _screenMode = ScreenMode.Main;
        _songPopup = false;
        if (_dock != PillDock.Floating) SetDock(PillDock.Floating);
        _songName = _showClock = true;
        _pillExtra = PillExtra.Date;
        _pillMusic = PillMusic.Visualizer;
        ApplyExtraSize();
        _pillProgress = PillProgressStyle.Line;
        // Room above the pill for its glow (normally the top of the screen cuts it off).
        Height = ActualHeight + 40;
        Root.Margin = new Thickness(0, TopOffset + 40, 0, 0);
        _media.UseDemo("Northern Lights", "Gnisten", "Demo", DemoCover(), TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(214));
        UpdateCompact();

        await Task.Delay(1800);
        SaveSnapshot(folder, "pill.png");

        _pillMusic = PillMusic.Cover;
        UpdateCompact();
        await Task.Delay(700);
        SaveSnapshot(folder, "pill-cover.png");
        _pillMusic = PillMusic.Visualizer;
        UpdateCompact();

        SetExpanded(true);
        await Task.Delay(1200);
        SaveSnapshot(folder, "card.png");

        foreach (var (widget, file, wait) in new (IIslandWidget, string, int)[]
                 { (_statsWidget, "system.png", 3000), (_timerWidget, "timer.png", 900), (_settingsWidget, "settings.png", 900) })
        {
            OpenWidget(widget);
            await Task.Delay(wait);
            SaveSnapshot(folder, file);
        }
        Application.Current.Shutdown();
    }

    /// <summary>Renders the pill (and its glow) at 2× with a transparent background.</summary>
    private void SaveSnapshot(string folder, string file)
    {
        var host = (FrameworkElement)VisualTreeHelper.GetChild(this, 0); // the whole window, including the room above the pill
        var bounds = Pill.TransformToAncestor(host).TransformBounds(new Rect(Pill.RenderSize));
        bounds.Inflate(32, 32);
        bounds.Intersect(new Rect(host.RenderSize));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(host) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds, Stretch = Stretch.Fill },
                null, new Rect(bounds.Size));
        var bitmap = new RenderTargetBitmap((int)(bounds.Width * 2), (int)(bounds.Height * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(System.IO.Path.Combine(folder, file));
        png.Save(stream);
    }

    /// <summary>A made-up cover: a warm gradient with a spark.</summary>
    private static BitmapSource DemoCover()
    {
        const int size = 256;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xFF, 0x9A, 0x3C), Color.FromRgb(0xC2, 0x2E, 0x7A), 45), null, new Rect(0, 0, size, size));
            dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x90, 0xFF, 0xF1, 0xC4), Color.FromArgb(0, 0xFF, 0xF1, 0xC4)), null, new Point(128, 128), 110, 110);
            // A four-point spark.
            var spark = Geometry.Parse("M128,48 C136,104 152,120 208,128 C152,136 136,152 128,208 C120,152 104,136 48,128 C104,120 120,104 128,48 Z");
            dc.DrawGeometry(Brushes.White, null, spark);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // ---- Keyboard shortcuts ----

    private bool _openedByKey;      // opened by a shortcut: takes the keyboard (Esc, Space, ← →) until closed
    private IntPtr _returnFocusTo;  // the app that was in front, to give the keyboard back to

    private void OnHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.ToggleIsland:
                if (_expanded && _openWidget == null) CloseFromKeyboard();
                else OpenFromKeyboard(null);
                break;
            case HotkeyAction.OpenNotes:
                if (_expanded && _openWidget == _notesWidget) CloseFromKeyboard();
                else OpenFromKeyboard(_notesWidget);
                break;
            case HotkeyAction.OpenClipboard:
                if (_expanded && _openWidget == _clipboardWidget) CloseFromKeyboard();
                else OpenFromKeyboard(_clipboardWidget);
                break;
            case HotkeyAction.PlayPause: _media.TogglePlayPause(); break;
            case HotkeyAction.NextSong: _media.Next(); break;
            case HotkeyAction.PreviousSong: _media.Previous(); break;
            case HotkeyAction.PickColour: _colorWidget.StartPick(); break;
            case HotkeyAction.ShowHide: UserHidden = !UserHidden; break;
        }
    }

    /// <summary>Opens the card and takes the keyboard, so it stays open until you press Esc, click
    /// elsewhere or switch apps (the mouse isn't over it, so hover rules don't apply).</summary>
    private void OpenFromKeyboard(IIslandWidget? widget)
    {
        if (_userHidden) UserHidden = false;
        if (!_shown) return; // hidden over a fullscreen app
        if (!_expanded) _returnFocusTo = Native.ForegroundWindow();
        _openedByKey = true;
        SetExpanded(true);
        OpenWidget(widget);
        UpdateKeyboardMode();
        Activate();
        Focus();
    }

    private void CloseFromKeyboard()
    {
        bool hadKeyboard = IsActive;
        SetExpanded(false);
        if (hadKeyboard && _returnFocusTo != IntPtr.Zero) Native.BringToFront(_returnFocusTo);
        _returnFocusTo = IntPtr.Zero;
    }

    /// <summary>Keys while the open island has the keyboard: Esc closes, Space plays/pauses,
    /// ← → change song (not while typing in a note).</summary>
    private void OnIslandKeyDown(object sender, KeyEventArgs e)
    {
        if (!_expanded) return;
        if (e.Key == Key.Escape) { CloseFromKeyboard(); e.Handled = true; return; }
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase || Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Space: _media.TogglePlayPause(); break;
            case Key.Right when _openWidget == null: _media.Next(); break;
            case Key.Left when _openWidget == null: _media.Previous(); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---- Screens: the main one, or follow the mouse to another monitor ----

    private ScreenMode _screenMode = ScreenMode.Main;
    private IntPtr _monitor = Native.PrimaryMonitor();
    private IntPtr _pendingMonitor;
    private DateTime _pendingSince;
    private bool _movingScreens;

    private void OnDisplaysChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => { if (_screenMode == ScreenMode.Main) _monitor = Native.PrimaryMonitor(); PlaceWindow(); });

    /// <summary>Called every tick: once the mouse has stayed on another screen for a moment, the island goes there.
    /// Not while it's in use (open card, a drag, a swipe), so it never jumps away from under the mouse.</summary>
    private void FollowMouseToScreen()
    {
        if (_screenMode != ScreenMode.FollowMouse || _hwnd == IntPtr.Zero || _movingScreens) return;
        if (_expanded || DraggingFiles || _swiping || _seeking || !_shown) return;

        IntPtr monitor = Native.MonitorAtCursor();
        if (monitor == _monitor) { _pendingMonitor = IntPtr.Zero; return; }
        if (monitor != _pendingMonitor) { _pendingMonitor = monitor; _pendingSince = DateTime.Now; return; }
        if (DateTime.Now - _pendingSince >= TimeSpan.FromMilliseconds(400)) MoveToScreen(monitor);
    }

    /// <summary>
    /// Slides up out of the top of this screen, then down into view on the other one. Out of view it
    /// draws nothing, so the window moves while empty (a see-through window carries its last drawn
    /// picture along, so moving it while the pill shows leaves a ghost on the new screen).
    /// </summary>
    private async void MoveToScreen(IntPtr monitor)
    {
        _pendingMonitor = IntPtr.Zero;
        if (monitor == _monitor || _hwnd == IntPtr.Zero) { _monitor = monitor; return; }
        _movingScreens = true;
        EnsureRootTransform();

        double offscreen = -(TopOffset + _compactH + 30); // pill and its glow fully above the top edge
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offscreen, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        });
        await Task.Delay(220);
        await WaitForFrames(3); // the empty frame is on screen now

        _monitor = monitor;
        PlaceWindow();
        _windowUnder = CheckWindowUnder();
        UpdateCompact();
        await WaitForFrames(3); // and drawn at the new place

        double restY = _shrunk ? -TopOffset : 0;
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offscreen, restY, TimeSpan.FromMilliseconds(380))
        {
            // A little settle when floating; attached it must not overshoot, or its top would leave the screen edge.
            EasingFunction = _dock == PillDock.Attached
                ? new CubicEase { EasingMode = EasingMode.EaseOut }
                : new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 },
        });
        await Task.Delay(380);
        _movingScreens = false;
        if (_shrunk != (restY != 0)) // shrink changed while it slid in
            _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_shrunk ? -TopOffset : 0, TimeSpan.FromMilliseconds(300)));
    }

    /// <summary>Waits until WPF has drawn this many more frames.</summary>
    private static Task WaitForFrames(int count)
    {
        var done = new TaskCompletionSource();
        int left = count;
        void OnRendering(object? sender, EventArgs e)
        {
            if (--left > 0) return;
            CompositionTarget.Rendering -= OnRendering;
            done.TrySetResult();
        }
        CompositionTarget.Rendering += OnRendering;
        return Task.WhenAny(done.Task, Task.Delay(200)); // never wait forever
    }

    /// <summary>Floating or attached to the top edge. The pill glides up or down to its new place.</summary>
    private void SetDock(PillDock dock)
    {
        double before = TopOffset;
        _dock = dock;
        PlaceWindow(); // moves Root to the new top gap
        if (_curW > 0) ApplyPillShape(_curW, _curH);
        if (_hwnd == IntPtr.Zero || _shrunk) return; // at startup, or tucked away as a line: nothing to animate
        EnsureRootTransform();
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(before - TopOffset, 0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>
    /// The window is a fixed transparent strip across the top of the primary screen, tall enough for the
    /// open card and the spring overshoot. The pill is placed inside it (left, middle or right).
    /// Transparent pixels are click-through, so only the pill takes the mouse.
    /// </summary>
    private void PlaceWindow()
    {
        if (_hwnd == IntPtr.Zero) return;
        Root.Margin = new Thickness(0, TopOffset, 0, 0);

        // Across the top of the island's screen (the main one unless it follows the mouse). Full width:
        // the pill is placed inside (see ApplyPosition). It sits TopOffset down (Root's margin), leaving room for the glow.
        if (Native.MonitorBounds(_monitor) is not Int32Rect screen) { _monitor = Native.PrimaryMonitor(); screen = Native.MonitorBounds(_monitor) ?? new Int32Rect(0, 0, Native.GetSystemMetrics(Native.SM_CXSCREEN), 1080); }
        double scale = Native.MonitorScale(_monitor);
        int w = screen.Width;
        int h = (int)Math.Round(CanvasH * scale);
        int x = screen.X;
        int y = screen.Y;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE);
    }

    // ---- Position: left, middle or right along the top of the screen ----

    private PillPosition _position = PillPosition.Middle;
    private const double EdgeGap = 12;                           // gap between the pill and the screen edge

    private readonly TranslateTransform _slide = new();

    /// <summary>
    /// Changes position with a slide. The window spans the whole top of the screen, so this is just the
    /// pill moving inside it: re-anchor it, offset it back to where it was, then ease the offset to zero.
    /// </summary>
    private void MoveTo(PillPosition position)
    {
        if (!_shown || !IsLoaded) { ApplyPosition(position); return; }

        EnsureRootTransform();
        double from = Pill.TranslatePoint(new Point(0, 0), Root).X + _slide.X; // where it is on screen now
        ApplyPosition(position);
        Root.UpdateLayout();
        double to = Pill.TranslatePoint(new Point(0, 0), Root).X;

        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from - to, 0, TimeSpan.FromMilliseconds(550))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    /// <summary>Anchors the pill to the chosen side, so it grows away from the screen edge when it opens.</summary>
    private void ApplyPosition(PillPosition position)
    {
        _position = position;
        var align = position switch
        {
            PillPosition.Left => HorizontalAlignment.Left,
            PillPosition.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        var side = position switch
        {
            PillPosition.Left => new Thickness(EdgeGap, 0, 0, 0),
            PillPosition.Right => new Thickness(0, 0, EdgeGap, 0),
            _ => new Thickness(0),
        };
        Glow.HorizontalAlignment = Pill.HorizontalAlignment = PillContent.HorizontalAlignment = Compact.HorizontalAlignment = ShrunkHitArea.HorizontalAlignment = align;
        ShrunkHitArea.Margin = side;
        Pill.Margin = PillContent.Margin = side;
        ApplyPillShape(_curW, _curH);
        PlaceWindow();
    }

    // ---- Pill shape & expand / collapse ----

    /// <summary>Collapsed width: just enough for the visualizer, clock and (if set) timer. Never wider than
    /// the area the content lives in (the open card's width): a long song name is shortened instead.</summary>
    private double CompactWidth
    {
        get
        {
            CompactSongName.MaxWidth = _songNameMaxWidth;
            CompactContent.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = Math.Ceiling(CompactContent.DesiredSize.Width) + 2 * _compactPadding;
            if (width > ExpandedW && CompactSongName.Visibility == Visibility.Visible)
            {
                CompactSongName.MaxWidth = Math.Max(30, _songNameMaxWidth - (width - ExpandedW));
                CompactContent.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                width = Math.Ceiling(CompactContent.DesiredSize.Width) + 2 * _compactPadding;
            }
            return Math.Min(width, ExpandedW);
        }
    }
    private double _songNameMaxWidth = 140;

    /// <summary>Sizes the black pill and clips the content to the same rounded shape.</summary>
    private void ApplyPillShape(double width, double height)
    {
        double radius = Math.Min(height / 2, ExpandedRadius);
        Pill.Width = width;
        Pill.Height = height;
        bool attached = _dock == PillDock.Attached; // flush with the top edge: square top corners
        Pill.CornerRadius = attached ? new CornerRadius(0, 0, radius, radius) : new CornerRadius(radius);
        Pill.BorderThickness = attached ? new Thickness(1, 0, 1, 1) : new Thickness(1);
        const double ring = 3; // the blur softens this into a haze just past the pill's edge
        Glow.Width = width + 2 * ring;
        Glow.Height = height + 2 * ring;
        Glow.CornerRadius = attached ? new CornerRadius(0, 0, radius + ring, radius + ring) : new CornerRadius(radius + ring);
        Glow.Margin = _position switch
        {
            PillPosition.Left => new Thickness(EdgeGap - ring, -ring, 0, 0),
            PillPosition.Right => new Thickness(0, -ring, EdgeGap - ring, 0),
            _ => new Thickness(0, -ring, 0, 0),
        };
        Compact.Width = width;

        // Content is laid out at full expanded size; clip it to the pill, anchored like the pill is.
        double clipX = _position switch
        {
            PillPosition.Left => 0,
            PillPosition.Right => ExpandedW - width,
            _ => (ExpandedW - width) / 2,
        };
        PillContent.Clip = PillGeometry(new Rect(clipX, 0, width, height), radius, attached);
        CoverBackdrop.Margin = new Thickness(clipX, 0, 0, 0);
        CoverBackdrop.Width = width;
        CoverBackdrop.Height = height;
    }

    /// <summary>The pill's outline: fully rounded, or with square top corners when attached.</summary>
    private static Geometry PillGeometry(Rect r, double radius, bool squareTop)
    {
        if (!squareTop) return new RectangleGeometry(r, radius, radius);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var corner = new Size(radius, radius);
            ctx.BeginFigure(r.TopLeft, true, true);
            ctx.LineTo(r.TopRight, false, false);
            ctx.LineTo(new Point(r.Right, r.Bottom - radius), false, false);
            ctx.ArcTo(new Point(r.Right - radius, r.Bottom), corner, 0, false, SweepDirection.Clockwise, false, false);
            ctx.LineTo(new Point(r.Left + radius, r.Bottom), false, false);
            ctx.ArcTo(new Point(r.Left, r.Bottom - radius), corner, 0, false, SweepDirection.Clockwise, false, false);
        }
        geometry.Freeze();
        return geometry;
    }

    private void AnimatePillTo(double width, double height)
    {
        _fromW = _curW; _fromH = _curH;
        _toW = width; _toH = height;
        _animStart = Stopwatch.GetTimestamp();

        if (!_animating)
        {
            _animating = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        double t = Math.Min(1, Stopwatch.GetElapsedTime(_animStart).TotalMilliseconds / AnimMs);
        double k = EaseOutBack(t);
        _curW = _fromW + (_toW - _fromW) * k;
        _curH = _fromH + (_toH - _fromH) * k;
        ApplyPillShape(_curW, _curH);

        if (t >= 1)
        {
            CompositionTarget.Rendering -= OnRendering;
            _animating = false;
        }
    }

    /// <summary>Ease-out with a slight overshoot, for the springy "island" feel.</summary>
    private static double EaseOutBack(double t)
    {
        const double c1 = 0.9, c3 = c1 + 1;
        return 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);
    }

    private void SetExpanded(bool expand)
    {
        if (_expanded == expand) return;
        _expanded = expand;
        UpdateCoverSpin(); // the open card's record turns too

        Fade(Compact, expand ? 0 : 1, expand ? 0 : 120);
        Fade(Expanded, expand ? 1 : 0, expand ? 90 : 0);
        Compact.IsHitTestVisible = !expand;
        Expanded.IsHitTestVisible = expand;

        if (expand)
        {
            _volumeShowUntil = _songShowUntil = _noticeShowUntil = default; // the open card replaces any pill popup
            if (_timerWidget.Timer.State == TimerState.Done) OpenWidget(_timerWidget);
            else _openWidget?.OnOpened();
            UpdateProgress();
            RefreshQuickToggles();
            AnimatePillTo(ExpandedW, ExpandedHeight);
        }
        else
        {
            // Back to the player, so the next hover opens on media rather than the last widget.
            OpenWidget(null);
            AnimatePillTo(CompactWidth, _compactH);
        }
        if (!expand) _openedByKey = false;
        UpdateKeyboardMode();
    }

    private static void Fade(UIElement element, double to, double delayMs)
    {
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(160))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
        });
    }

    // ---- Fullscreen / user hiding ----

    /// <summary>
    /// Fades the island out while a fullscreen app (video, game, presentation) is active on its monitor,
    /// or when hidden from the tray. A finished timer still shows through for a few seconds.
    /// </summary>
    private void UpdateVisibility()
    {
        bool alerting = DateTime.Now < _holdOpenUntil;
        bool show = !_userHidden && (!_fullscreenActive || alerting);
        if (show == _shown) return;
        _shown = show;

        if (show)
        {
            Show();
            Root.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
        }
        else
        {
            SetExpanded(false);
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150));
            fade.Completed += (_, _) => { if (!_shown) Hide(); };
            Root.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void OnTick()
    {
        // A drag that was cancelled (Esc) or dropped somewhere else while over the card.
        if (_dragInside && !Native.MouseButtonDown) { _dragInside = false; EndFileDrag(); }
        FollowMouseToScreen();
        if (_hwnd != IntPtr.Zero) _fullscreenActive = Native.IsFullscreenAppOnOwnScreen(_hwnd);
        _windowUnder = CheckWindowUnder();
        UpdateVisibility();

        if (HasMediaNow) _hadMediaAt = DateTime.Now; // still playing: a stop starts the grace period from now
        foreach (var widget in _allWidgets) widget.Tick(); // hidden ones too (a running timer)
        _playersWidget.Tick();
        UpdateCompact();
        if (_expanded)
        {
            UpdateProgress();
            if (_openWidget == null && ++_quickTicks % 4 == 0) RefreshQuickToggles(); // follow changes made elsewhere
            FitExpandedHeight(); // an open widget may have grown or shrunk (e.g. apps added to the mixer)
        }

        // Backstop: close again after an automatic open (timer finished) once the mouse is away.
        if (_expanded && !PinOpen && !Root.IsMouseOver && !IsActive && !_seeking && !DraggingFiles && DateTime.Now >= _holdOpenUntil
            && DateTime.Now - _mouseLeftAt > TimeSpan.FromMilliseconds(600))
            SetExpanded(false);
    }

    // ---- Collapsed view: visualizer · clock · timer ----

    private PillSize _pillSize = PillSize.Medium;

    /// <summary>Size of the collapsed pill. Changing it animates the pill to the new size.</summary>
    public PillSize PillSize
    {
        get => _pillSize;
        set
        {
            _pillSize = value;
            if (IsLoaded) ApplyPillSize(animate: true);
        }
    }

    private void ApplyPillSize(bool animate)
    {
        var (height, font, barHeight, barWidth, iconSize, padding, gap) = _pillSize switch
        {
            PillSize.Small => (25.0, 10.0, 8.0, 2.0, 8.0, 10.0, 7.0),
            PillSize.Large => (40.0, 15.0, 17.0, 4.0, 13.0, 18.0, 13.0),
            _ => (32.0, 12.0, 12.0, 3.0, 10.0, 14.0, 10.0),
        };

        _compactH = height;
        _compactPadding = padding;
        _compactGap = gap;

        Compact.Height = height;
        CompactClock.FontSize = font;
        CompactTimerText.FontSize = font;
        CompactTimerIcon.FontSize = iconSize;
        CompactTimer.Margin = new Thickness(gap, 0, 0, 0);
        CompactSongName.FontSize = font;
        CompactSongName.Margin = new Thickness(gap, 0, 0, 0);
        CompactSongName.MaxWidth = _songNameMaxWidth = 140 * font / 12;
        _extraFont = font;
        _extraGap = gap;
        _extraIconSize = iconSize;
        ApplyExtraSize();
        // Flush with the bottom edge, full width; the pill's rounded clip shapes its ends.
        CompactProgress.Height = height >= 32 ? 3 : 2;
        CompactProgress.Margin = new Thickness(0);

        foreach (var bar in BarShapes.Children.OfType<Rectangle>())
        {
            bar.Height = barHeight;
            bar.Width = barWidth;
            bar.RadiusX = bar.RadiusY = barWidth / 2;
        }
        SizeVisualizerStyles(barHeight, barWidth);

        // Volume level (after scrolling) and song popup scale with the pill.
        double scale = font / 12;
        CompactVolumeIcon.FontSize = iconSize + 2;
        CompactVolumeTrack.Width = 60 * scale;
        CompactVolumeTrack.Margin = new Thickness(gap * 0.8, 0, 0, 0);
        CompactVolumeText.FontSize = font;
        CompactVolumeText.Width = font * 1.9; // room for "100" so the pill doesn't jitter
        CompactVolumeText.Margin = new Thickness(gap * 0.6, 0, 0, 0);

        double art = Math.Round(height * 0.66);
        CompactArt.Width = CompactArt.Height = art;
        CompactArt.CornerRadius = new CornerRadius(art * 0.25);
        CompactCover.Width = CompactCover.Height = art;
        UpdateCoverSpin(); // its shape, for the new size
        CompactSongTitle.FontSize = CompactSongArtist.FontSize = font;
        CompactSongTitle.MaxWidth = 150 * scale;
        CompactSongArtist.MaxWidth = 90 * scale;
        CompactSongTitle.Margin = new Thickness(gap * 0.8, 0, 0, 0);
        CompactSongArtist.Margin = new Thickness(gap * 0.6, 0, 0, 0);

        CompactNoticeThumb.Width = CompactNoticeThumb.Height = art;
        CompactNoticeThumb.CornerRadius = new CornerRadius(art * 0.2);
        CompactNoticeIcon.FontSize = iconSize + 2;
        CompactNoticeTitle.FontSize = CompactNoticeText.FontSize = font;
        CompactNoticeTitle.Margin = new Thickness(gap * 0.7, 0, 0, 0);
        CompactNoticeText.Margin = new Thickness(gap * 0.6, 0, 0, 0);
        CompactNoticeText.MaxWidth = 170 * scale;
        CompactNoticeTitle.MaxWidth = 130 * scale;

        if (animate) UpdateCompact(); // re-measures and springs the pill to its new size
    }

    private void UpdateCompact()
    {
        CompactClock.Text = DateTime.Now.ToString("t");

        // Visualizer: shown while music plays. With no media app at all (a game, a call...) it
        // follows the sound itself. A paused player hides it even if other sounds are playing.
        bool wantBars = _media.IsPlaying
            || (!_media.HasSession && DateTime.Now - _lastAudibleAt < TimeSpan.FromSeconds(0.5));
        if (wantBars) _barsWantedAt = DateTime.Now;

        // Stay visible for a grace period after the audio stops, so the gap between two songs
        // (the next one loading) doesn't make the pill shrink and grow again.
        bool showBars = DateTime.Now - _barsWantedAt < BarsHideDelay;

        // A volume change or a new song briefly takes the pill over.
        bool showVolume = DateTime.Now < _volumeShowUntil;
        bool showNotice = !showVolume && DateTime.Now < _noticeShowUntil;
        bool showSong = !showVolume && !showNotice && DateTime.Now < _songShowUntil;
        bool normal = !showVolume && !showSong && !showNotice;
        CompactNotice.Visibility = showNotice ? Visibility.Visible : Visibility.Collapsed;
        CompactVolume.Visibility = showVolume ? Visibility.Visible : Visibility.Collapsed;
        CompactSong.Visibility = showSong ? Visibility.Visible : Visibility.Collapsed;
        CompactClock.Visibility = normal && _showClock ? Visibility.Visible : Visibility.Collapsed;

        // Over a maximised window: a thin line, unless the mouse is on it or something needs showing.
        // The hover target stays while a maximised window is in front, so a mouse at the very top edge
        // still counts as on the island while it grows back (otherwise it would shrink again and flicker).
        ShrunkHitArea.Visibility = _windowUnder && !_expanded ? Visibility.Visible : Visibility.Collapsed;
        SetShrunk(_windowUnder && normal && !_expanded && !Root.IsMouseOver && !DraggingFiles
                  && DateTime.Now >= _holdOpenUntil);

        // The cover instead of the bars, if chosen and the player has one (a game or call has no cover: bars then).
        bool showCover = _pillMusic == PillMusic.Cover && showBars && HasMediaNow && _media.Art != null;
        CompactCover.Visibility = normal && showCover ? Visibility.Visible : Visibility.Collapsed;
        UpdateCoverSpin();
        Bars.Visibility = normal && showBars && !showCover ? Visibility.Visible : Visibility.Collapsed;
        bool showName = _songName && normal && showBars && HasMediaNow;
        CompactSongName.Visibility = showName ? Visibility.Visible : Visibility.Collapsed;
        if (showName && CompactSongName.Text != _media.Title) CompactSongName.Text = _media.Title;
        UpdateGlow(showBars && !_shrunk);

        var timer = _timerWidget.Timer;
        CompactTimer.Visibility = normal && _timerWidget.IsActive ? Visibility.Visible : Visibility.Collapsed;
        CompactExtra.Visibility = normal && !_timerWidget.IsActive && UpdateExtra() ? Visibility.Visible : Visibility.Collapsed;

        // A gap before each shown item, except the first (the clock can be hidden, so any of them can be first).
        bool before = false;
        foreach (var item in new FrameworkElement[] { CompactCover, Bars, CompactSongName, CompactClock, CompactTimer, CompactExtra })
        {
            if (item.Visibility != Visibility.Visible) continue;
            item.Margin = new Thickness(before ? _compactGap : 0, 0, 0, 0);
            before = true;
        }
        if (_timerWidget.IsActive)
        {
            string brush = timer.State == TimerState.Paused ? "TextSecondary" : "AccentBrush";
            CompactTimerIcon.SetResourceReference(TextBlock.ForegroundProperty, brush);
            CompactTimerText.SetResourceReference(TextBlock.ForegroundProperty, brush);
            CompactTimerText.Text = timer.State == TimerState.Done ? "Done" : TimerWidget.Format(timer.Remaining);
        }

        // Progress in the pill (line or fill), never over the volume level. A running or paused
        // timer comes first and drains as it counts down; otherwise the song's progress shows.
        // The value itself is redrawn every screen frame (OnProgressFrame) so it moves smoothly.
        _progressFromTimer = timer.State is TimerState.Running or TimerState.Paused && timer.Duration > TimeSpan.Zero;
        bool showProgress = _pillProgress != PillProgressStyle.Off && !showVolume
                            && (_progressFromTimer || (showBars && _media.HasSession)) && CurrentProgress().HasValue;
        bool fill = _pillProgress == PillProgressStyle.Fill;
        CompactProgress.Visibility = showProgress && !fill ? Visibility.Visible : Visibility.Collapsed;
        CompactProgressBack.Visibility = showProgress && fill ? Visibility.Visible : Visibility.Collapsed;
        SetProgressFrames(showProgress && !_expanded);

        // Resize to fit what's showing (visualizer, countdown, or just the line) while collapsed.
        double w = _shrunk ? LineW : CompactWidth, h = _shrunk ? LineH : _compactH;
        if (!_expanded && (Math.Abs(_toW - w) > 0.5 || Math.Abs(_toH - h) > 0.5))
            AnimatePillTo(w, h);
    }

    private bool _progressFromTimer, _progressFrames;
    private double _progressShown = -1;

    /// <summary>What the pill's progress should show right now: the timer if one runs, else the song.</summary>
    private double? CurrentProgress()
    {
        if (_progressFromTimer)
        {
            var timer = _timerWidget.Timer;
            return Math.Clamp(timer.Remaining / timer.Duration, 0, 1);
        }
        var (pos, dur) = _media.GetTimeline();
        return dur > TimeSpan.Zero ? Math.Clamp(pos / dur, 0, 1) : null;
    }

    private void SetProgressFrames(bool on)
    {
        if (on == _progressFrames) return;
        _progressFrames = on;
        if (on) CompositionTarget.Rendering += OnProgressFrame;
        else CompositionTarget.Rendering -= OnProgressFrame;
    }

    /// <summary>Runs once per rendered frame while the progress shows. Small changes (normal playback)
    /// are applied directly; big ones (song change, seek, new timer) ease over a few frames.</summary>
    private void OnProgressFrame(object? sender, EventArgs e)
    {
        if (CurrentProgress() is not double target) return;
        double shown = _progressShown < 0 || Math.Abs(target - _progressShown) < 0.01
            ? target
            : _progressShown + (target - _progressShown) * 0.2;
        if (Math.Abs(shown - _progressShown) < 0.00005) return;
        _progressShown = shown;
        CompactProgressScale.ScaleX = CompactProgressBackScale.ScaleX = shown;
    }

    // ---- Spinning cover: the pill's cover turns like a record while music plays (optional) ----

    private bool _spinCover, _spinning;
    private readonly RotateTransform _spin = new();

    /// <summary>The disc around the label: near-black with faint rings, so it shows on the black pill.</summary>
    private static readonly Brush Grooves = MakeGrooves();
    private static Brush MakeGrooves()
    {
        var brush = new RadialGradientBrush();
        foreach (var (offset, shade) in new[] { (0.68, 0x26), (0.76, 0x18), (0.84, 0x24), (0.92, 0x16), (1.0, 0x20) })
            brush.GradientStops.Add(new GradientStop(Color.FromRgb((byte)shade, (byte)shade, (byte)shade), offset));
        brush.Freeze();
        return brush;
    }

    private void UpdateCoverSpin()
    {
        // A record only with the cover in the pill (the setting belongs to that choice); then the open
        // card's cover is one too, and both turn together.
        bool record = _spinCover && _pillMusic == PillMusic.Cover;
        if (CompactCover.RenderTransform != _spin)
        {
            CompactCover.RenderTransform = ExpArtBox.RenderTransform = _spin; // one rotation, shared
            CompactCover.RenderTransformOrigin = ExpArtBox.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        if (record != _record || CompactCover.Width != _recordSize)
        {
            _record = record; _recordSize = CompactCover.Width;
            ShapeRecord(CompactCover, null, record);
            ShapeRecord(ExpArt, ExpArtFade, record);
            ExpArtHole.Visibility = record ? Visibility.Visible : Visibility.Collapsed;
            if (!record) { _spin.BeginAnimation(RotateTransform.AngleProperty, null); _spin.Angle = 0; _spinning = false; }
        }

        bool spin = record && _media.IsPlaying && (CompactCover.Visibility == Visibility.Visible || _expanded);
        if (spin == _spinning) return;
        _spinning = spin;
        double angle = _spin.Angle % 360;
        if (spin) // one turn every 8 seconds, from where it stopped
            _spin.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(angle, angle + 360, TimeSpan.FromSeconds(8)) { RepeatBehavior = RepeatBehavior.Forever });
        else // paused: it stays where it is, like a record stopping
        {
            _spin.BeginAnimation(RotateTransform.AngleProperty, null);
            _spin.Angle = angle;
        }
    }
    private bool _record;
    private double _recordSize = double.NaN;

    /// <summary>A record: the cover is the label in the middle of a dark, grooved disc (with a hole).
    /// Otherwise the usual rounded square.</summary>
    private static void ShapeRecord(Border cover, Border? fade, bool record)
    {
        double size = double.IsNaN(cover.Width) ? ((FrameworkElement)cover.Parent).Width : cover.Width;
        if (double.IsNaN(size)) return;
        bool pill = fade == null; // the pill's cover: rounder corners, and its hole is its own child
        foreach (var border in fade == null ? new[] { cover } : new[] { cover, fade })
        {
            border.CornerRadius = new CornerRadius(record ? size / 2 : pill ? size * 0.25 : 10);
            border.BorderThickness = new Thickness(record ? size * 0.16 : 0);
            border.BorderBrush = record ? Grooves : null;
        }
        if (pill)
            cover.Child = record ? new Ellipse
            {
                Width = Math.Max(2, size * 0.1), Height = Math.Max(2, size * 0.1),
                Fill = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            } : null;
    }

    // ---- Visualizer styles: bars, a wave, or dots ----

    private VisualizerStyle _vizStyle;
    private ScaleTransform[] _dots = [];
    private double _wavePhase;

    private void ApplyVisualizerStyle()
    {
        BarShapes.Visibility = _vizStyle == VisualizerStyle.Bars ? Visibility.Visible : Visibility.Collapsed;
        Wave.Visibility = _vizStyle == VisualizerStyle.Wave ? Visibility.Visible : Visibility.Collapsed;
        Dots.Visibility = _vizStyle == VisualizerStyle.Dots ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The wave and dots take exactly the room of the four bars (each bar is its width plus 2 px).</summary>
    private void SizeVisualizerStyles(double barHeight, double barWidth)
    {
        Wave.Width = 4 * (barWidth + 2);
        Wave.Height = barHeight;
        Wave.StrokeThickness = Math.Max(1.5, barWidth * 0.7);

        double dot = barWidth + 2;
        if (Dots.Children.Count == 0)
        {
            _dots = new ScaleTransform[4];
            for (int i = 0; i < 4; i++)
            {
                _dots[i] = new ScaleTransform(0.45, 0.45);
                var ellipse = new Ellipse { RenderTransform = _dots[i], RenderTransformOrigin = new Point(0.5, 0.5) };
                ellipse.SetResourceReference(Shape.FillProperty, "MediaAccent");
                Dots.Children.Add(ellipse);
            }
        }
        foreach (Ellipse e in Dots.Children)
        {
            e.Width = e.Height = dot;
            e.Margin = new Thickness(0);
        }
        Dots.Height = barHeight;
    }

    /// <summary>A smooth line: each of the four bands moves its own ripple, calmer towards the ends.</summary>
    private void DrawWave()
    {
        double w = Wave.Width, h = Wave.Height, pad = Wave.StrokeThickness / 2 + 0.5;
        if (double.IsNaN(w) || double.IsNaN(h) || w <= 0) return;
        double loudness = _bandLevels.Average();
        _wavePhase += 0.18 + 0.35 * loudness; // flows faster when louder

        const int points = 28;
        double mid = h / 2, room = mid - pad;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            for (int p = 0; p <= points; p++)
            {
                double t = (double)p / points;
                double y = 0.12 * Math.Sin(2 * Math.PI * 1.5 * t + _wavePhase); // a gentle sway even when quiet
                for (int i = 0; i < 4; i++)
                    y += _bandLevels[i] * 0.5 * Math.Sin(2 * Math.PI * (1 + i * 0.75) * t - _wavePhase * (1 + i * 0.4));
                y *= Math.Sin(Math.PI * t); // taper to the middle line at both ends
                var point = new Point(pad + t * (w - 2 * pad), mid - Math.Clamp(y, -1, 1) * room);
                if (p == 0) g.BeginFigure(point, false, false); else g.LineTo(point, true, true);
            }
        }
        geometry.Freeze();
        Wave.Data = geometry;
    }

    private void UpdateVisualizer()
    {
        if (!_shown) { if (_pulse > 0) UpdateGlowPulse(false); return; } // also runs while open, for the glow pulse

        _spectrum.GetLevels(_bandTargets);
        if (SnapshotDir != null) { _bandTargets[0] = 0.55f; _bandTargets[1] = 0.95f; _bandTargets[2] = 0.7f; _bandTargets[3] = 0.4f; } // a lively demo
        if (_bandTargets.Any(t => t > 0.05f)) _lastAudibleAt = DateTime.Now;
        for (int i = 0; i < _bars.Length; i++)
        {
            double target = _bandTargets[i], level = _bandLevels[i];
            // Fast attack, slower release, so the bars punch on beats and fall smoothly.
            level = target > level ? level + (target - level) * 0.6 : level * 0.8 + target * 0.2;
            _bandLevels[i] = level;
        }
        switch (_vizStyle)
        {
            case VisualizerStyle.Wave: DrawWave(); break;
            case VisualizerStyle.Dots:
                for (int i = 0; i < _dots.Length; i++)
                {
                    _dots[i].ScaleX = _dots[i].ScaleY = 0.45 + 0.55 * _bandLevels[i];
                    ((UIElement)Dots.Children[i]).Opacity = 0.55 + 0.45 * _bandLevels[i];
                }
                break;
            default:
                for (int i = 0; i < _bars.Length; i++) _bars[i].ScaleY = 0.22 + 0.78 * _bandLevels[i];
                break;
        }
        UpdateGlowPulse(true);
    }

    // ---- Media (left of expanded view) ----

    // Between songs the player often reports "nothing" for a moment. Keep the last song on screen
    // for a few seconds so the card doesn't flash "Nothing playing" and back.
    private static readonly TimeSpan MediaGoneDelay = TimeSpan.FromSeconds(3);
    private DateTime _hadMediaAt;
    private readonly DispatcherTimer _mediaGoneCheck = new();

    private bool HasMediaNow => _media.HasSession && !string.IsNullOrEmpty(_media.Title);
    private bool InMediaGrace => !HasMediaNow && DateTime.Now - _hadMediaAt < MediaGoneDelay;

    private void UpdateMedia()
    {
        bool has = HasMediaNow;
        if (has) _hadMediaAt = DateTime.Now;
        else if (InMediaGrace)
        {
            // Hold the last song; look again once the grace period is over.
            _mediaGoneCheck.Stop();
            _mediaGoneCheck.Interval = MediaGoneDelay - (DateTime.Now - _hadMediaAt) + TimeSpan.FromMilliseconds(50);
            _mediaGoneCheck.Start();
            PlayBtn.Content = _media.IsPlaying ? "\uE769" : "\uE768";
            UpdateCompact();
            return;
        }

        MediaTitle.Text = has ? _media.Title : "Nothing playing";
        MediaArtist.Text = has ? _media.Artist : "Play something to see it here";

        // Several apps with media: show which one this is; a click opens the picker.
        var current = _media.Players.FirstOrDefault(p => p.Id == _media.PlayerId);
        bool several = _media.Players.Count > 1 && current.Id != null;
        PlayerBtn.Visibility = several ? Visibility.Visible : Visibility.Collapsed;
        if (several)
        {
            PlayerBtn.Content = current.Name;
            PlayerBtn.ToolTip = $"{_media.Players.Count} apps are playing · choose one";
        }
        else if (_openWidget == _playersWidget) OpenWidget(null); // down to one player: nothing to pick

        ShowCover(has ? _media.Art : null, has ? _media.Title + "\n" + _media.Artist : "");
        UpdateCoverBackdrop();
        UpdateMediaColor();

        // New song: pop the cover and title up in the pill for a few seconds.
        if (has)
        {
            string song = _media.Title + "\n" + _media.Artist;
            if (_lastSong != null && song != _lastSong && _songPopup && !_expanded)
                _songShowUntil = DateTime.Now + SongPopupTime;
            if (_lastSong != null && song != _lastSong && _songBounce && !_expanded && _shown) Bounce();
            _lastSong = song;

            CompactSongTitle.Text = _media.Title;
            CompactSongArtist.Text = _media.Artist;
            CompactSongArtist.Visibility = string.IsNullOrEmpty(_media.Artist) ? Visibility.Collapsed : Visibility.Visible;
            if (_media.Art != null) CompactArt.Background = CompactCover.Background = new ImageBrush(_media.Art) { Stretch = Stretch.UniformToFill };
            else { CompactArt.SetResourceReference(Border.BackgroundProperty, "SubtleFill"); CompactCover.Background = null; }
        }

        PlayBtn.Content = _media.IsPlaying ? "\uE769" : "\uE768";
        PlayBtn.ToolTip = _media.IsPlaying ? "Pause" : "Play";
        PlayBtn.IsEnabled = has && _media.CanPlayPause;
        PrevBtn.IsEnabled = has && _media.CanPrevious;
        NextBtn.IsEnabled = has && _media.CanNext;

        UpdateProgress();
        UpdateCompact(); // show/hide the visualizer right away on play/pause
    }

    private BitmapSource? _shownArt;
    private string _shownArtSong = "";

    /// <summary>
    /// Shows the cover. A new song (or a cover arriving where there was none) cross-fades from the
    /// old cover; a refresh of the same cover just swaps it in.
    /// </summary>
    private void ShowCover(BitmapSource? image, string song)
    {
        if (image == _shownArt) return;
        bool fade = song != _shownArtSong || (_shownArt == null && image != null);
        _shownArt = image;
        _shownArtSong = song;

        if (fade && IsLoaded)
        {
            // Old cover on top, new one underneath, then fade the top away.
            ExpArtFade.Background = ExpArt.Background;
            ExpArtFade.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(450))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut },
            });
        }
        SetArt(ExpArt, ExpArtIcon, image);
    }

    private static void SetArt(Border frame, TextBlock placeholder, BitmapSource? image)
    {
        if (image != null)
        {
            frame.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            placeholder.Visibility = Visibility.Collapsed;
        }
        else
        {
            frame.SetResourceReference(Border.BackgroundProperty, "SubtleFill");
            placeholder.Visibility = Visibility.Visible;
        }
    }

    private void UpdateProgress()
    {
        // Just scrolled the volume: show that instead of the song position for a moment.
        bool showVolume = _expanded && DateTime.Now < _volumeShowUntil;
        VolumeRow.Visibility = showVolume ? Visibility.Visible : Visibility.Collapsed;
        if (showVolume)
        {
            ProgressRow.Visibility = Visibility.Hidden;
            return;
        }

        var (pos, dur) = _media.GetTimeline();
        if (dur <= TimeSpan.Zero || !_media.HasSession)
        {
            if (InMediaGrace) return; // keep the last song's bar while the next one loads
            ProgressRow.Visibility = Visibility.Hidden;
            return;
        }

        ProgressRow.Visibility = Visibility.Visible;
        SeekArea.Cursor = _media.CanSeek ? Cursors.Hand : null;
        if (_seeking) return; // the drag owns the bar until release

        DurText.Text = FormatTrackTime(dur);
        ShowProgress(pos / dur, pos);
    }

    private void ShowProgress(double fraction, TimeSpan pos)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        PosText.Text = FormatTrackTime(pos);
        ProgressFill.Width = Math.Max(0, Track.ActualWidth * fraction);
        SeekThumbX.X = Track.ActualWidth * fraction - SeekThumb.Width / 2;
    }

    private static string FormatTrackTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    // ---- Seeking: click to jump, drag to scrub; the seek is sent on release ----

    private bool _seeking;
    private double _seekFraction;

    private void Seek_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_media.CanSeek || _media.GetTimeline().Duration <= TimeSpan.Zero) return;
        _seeking = true;
        SeekArea.CaptureMouse();
        ScrubTo(e);
        e.Handled = true;
    }

    private void Seek_MouseMove(object sender, MouseEventArgs e)
    {
        if (_seeking) ScrubTo(e);
    }

    private void Seek_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_seeking) return;
        ScrubTo(e);
        var dur = _media.GetTimeline().Duration;
        _media.Seek(TimeSpan.FromTicks((long)(dur.Ticks * _seekFraction)));
        EndSeek();
        e.Handled = true;
    }

    // Capture lost without a release (e.g. Alt+Tab): cancel without seeking.
    private void Seek_LostCapture(object sender, MouseEventArgs e)
    {
        if (_seeking) EndSeek();
    }

    private void EndSeek()
    {
        _seeking = false;
        if (SeekArea.IsMouseCaptured) SeekArea.ReleaseMouseCapture();
        UpdateProgress();
        Seek_HoverChanged(this, null);
    }

    private void ScrubTo(MouseEventArgs e)
    {
        var dur = _media.GetTimeline().Duration;
        if (Track.ActualWidth <= 0) return;
        _seekFraction = Math.Clamp(e.GetPosition(Track).X / Track.ActualWidth, 0, 1);
        ShowProgress(_seekFraction, TimeSpan.FromTicks((long)(dur.Ticks * _seekFraction)));
    }

    private void Seek_HoverChanged(object sender, MouseEventArgs? e)
    {
        bool show = _media.CanSeek && (SeekArea.IsMouseOver || _seeking);
        SeekThumb.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(120)));
    }

    private void Player_Click(object sender, RoutedEventArgs e) =>
        OpenWidget(_openWidget == _playersWidget ? null : _playersWidget);

    private void OnPlayerPicked(string id)
    {
        _media.SelectPlayer(id);
        OpenWidget(null); // back to the player, now showing the pick
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => _media.Previous();
    private void PlayPause_Click(object sender, RoutedEventArgs e) => _media.TogglePlayPause();
    private void Next_Click(object sender, RoutedEventArgs e) => _media.Next();

    // ---- Quick toggles (either side of the playback buttons) ----

    /// <summary>Re-reads the real state, so changes made elsewhere in Windows show up.</summary>
    private void RefreshQuickToggles()
    {
        ShowToggle(DndChip, SystemToggles.DoNotDisturb, "Do not disturb");
        ShowToggle(DarkChip, SystemToggles.DarkMode, "Dark mode");
    }

    private static void ShowToggle(System.Windows.Controls.Primitives.ToggleButton chip, bool? state, string name)
    {
        chip.ToolTip = state == null ? $"{name}: not available" : $"{name}: {(state == true ? "on" : "off")}";
        chip.IsEnabled = state != null; // greyed out when this PC doesn't have the setting
        chip.IsChecked = state == true;
    }

    private void Dnd_Click(object sender, RoutedEventArgs e)
    {
        SystemToggles.DoNotDisturb = DndChip.IsChecked == true;
        RefreshQuickToggles();
    }

    private async void Dark_Click(object sender, RoutedEventArgs e)
    {
        bool dark = DarkChip.IsChecked == true;
        // Telling every window about the change can take a moment, so don't block the island.
        await Task.Run(() => SystemToggles.DarkMode = dark);
        RefreshQuickToggles();
    }

    private void QuickSettings_Click(object sender, RoutedEventArgs e) => OpenWidget(_settingsWidget);

    // ---- Widgets (toolbar in the expanded view) ----

    private readonly Dictionary<IIslandWidget, Button> _toolbarButtons = [];

    /// <summary>Expanded height: the media card, or the open widget plus its header.</summary>
    private double ExpandedHeight => _openWidget == null
        ? MediaPageH
        : Math.Min(MaxExpandedH, WidgetChromeH + _openWidget.ContentHeight);

    private void FitExpandedHeight()
    {
        if (_openWidget != null) WidgetHost.Height = _openWidget.ContentHeight;
        if (_expanded && Math.Abs(_toH - ExpandedHeight) > 0.5) AnimatePillTo(ExpandedW, ExpandedHeight);
    }

    // ---- Scroll on the pill for volume ----

    private static readonly TimeSpan VolumeShowTime = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan SongPopupTime = TimeSpan.FromSeconds(4);
    private DateTime _volumeShowUntil, _songShowUntil, _noticeShowUntil;
    private static readonly TimeSpan NoticeTime = TimeSpan.FromSeconds(2.5);
    private string? _lastSong;
    private bool _scrolledOnPill, _scrollForVolume = true, _songPopup = true, _songName, _showClock = true;
    private PillMusic _pillMusic = PillMusic.Visualizer;

    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_MOUSEHWHEEL = 0x020E;
    private int _sideScroll;
    private DateTime _sideScrollAt, _sideSwipeAt;

    /// <summary>Adds up a touchpad's sideways scroll on the closed pill; a long enough push is one swipe.</summary>
    private bool OnSideScroll(int delta)
    {
        if (_expanded || !_shown) return false;
        var now = DateTime.Now;
        if (now - _sideScrollAt > TimeSpan.FromMilliseconds(400)) _sideScroll = 0; // a new gesture
        _sideScrollAt = now;
        if (now - _sideSwipeAt < TimeSpan.FromMilliseconds(700)) return true; // the rest of a swipe that already fired

        _sideScroll += delta;
        if (Math.Abs(_sideScroll) < 240) return true;
        // Scrolling right means the fingers moved left (content follows the fingers).
        RunSwipe(_sideScroll > 0 ? SwipeDirection.Left : SwipeDirection.Right);
        _sideScroll = 0;
        _sideSwipeAt = now;
        return true;
    }

    /// <summary>
    /// Scrolling over the pill, or over the open media card, changes the system volume.
    /// Returns false to leave the wheel to an open widget (its sliders and lists scroll normally).
    /// </summary>
    private bool OnWheel(int delta)
    {
        if (!_scrollForVolume || !_shown) return false;
        if (_expanded && _openWidget != null) return false;
        if (!_expanded)
        {
            _expandDelay.Stop();
            _scrolledOnPill = true; // stay small until the mouse leaves
        }

        _mixer.Refresh();
        float volume = Math.Clamp(_mixer.MasterVolume + delta / 120f * 0.02f, 0, 1); // 2% per notch
        _mixer.MasterVolume = volume;
        if (delta > 0 && _mixer.Muted) _mixer.Muted = false; // scrolling up unmutes

        ShowVolumeLevel(volume);
        return true;
    }

    // ---- Volume changes from anywhere (keyboard keys, the taskbar, other apps) ----

    private float _watchedVolume = -1;
    private bool _watchedMuted;
    private int _watchTicks;

    /// <summary>Pops the level up in the island whenever the system volume or mute changes.</summary>
    private void WatchVolume()
    {
        // Re-check the output device every 2 s (headphones plugged in, etc.); a new device isn't a "change".
        if (_watchTicks++ % 20 == 0 && _mixer.Refresh()) _watchedVolume = -1;

        float volume = _mixer.MasterVolume;
        bool muted = _mixer.Muted;
        bool changed = _watchedVolume >= 0 && (Math.Abs(volume - _watchedVolume) > 0.001f || muted != _watchedMuted);
        _watchedVolume = volume;
        _watchedMuted = muted;

        if (changed && _shown) ShowVolumeLevel(volume);
    }

    /// <summary>Shows the volume level in the pill for a moment.</summary>
    private void ShowVolumeLevel(float volume)
    {
        bool muted = _mixer.Muted || volume <= 0.001f;
        CompactVolumeIcon.Text = muted ? "\uE74F" : volume < 0.34 ? "\uE993" : volume < 0.67 ? "\uE994" : "\uE995";
        CompactVolumeFill.Width = CompactVolumeTrack.Width * (muted ? 0 : volume);
        CompactVolumeText.Text = $"{Math.Round(volume * 100):0}";

        // Same level on the open media card, in place of the progress bar.
        VolumeRowIcon.Text = CompactVolumeIcon.Text;
        VolumeRowScale.ScaleX = muted ? 0 : volume; // a share of the track, so it works before layout
        VolumeRowText.Text = CompactVolumeText.Text;

        _volumeShowUntil = DateTime.Now + VolumeShowTime;
        UpdateCompact();
        if (_expanded) UpdateProgress();
    }

    // ---- Settings (from the settings window; applied live) ----

    private void OnSettingsChanged() => Dispatcher.BeginInvoke(ApplySettings);

    private void ApplySettings()
    {
        _scrollForVolume = Settings.ScrollForVolume;
        _songPopup = Settings.SongPopup;
        Hotkeys.Register(); // shortcuts may have changed
        if (Settings.PillMusic != _pillMusic) { _pillMusic = Settings.PillMusic; UpdateCompact(); }
        if (Settings.ShowClock != _showClock) { _showClock = Settings.ShowClock; UpdateCompact(); }
        if (Settings.SongName != _songName) { _songName = Settings.SongName; UpdateCompact(); }
        if (Settings.PillExtra != _pillExtra) { _pillExtra = Settings.PillExtra; ApplyExtraSize(); UpdateCompact(); }
        _glowEnabled = Settings.Glow;
        _glowPulse = Settings.GlowPulse; _pulseStrength = Settings.GlowPulseStrength;
        if (Settings.Visualizer != _vizStyle) { _vizStyle = Settings.Visualizer; ApplyVisualizerStyle(); }
        if (Settings.SpinningCover != _spinCover) { _spinCover = Settings.SpinningCover; UpdateCoverSpin(); }
        _songBounce = Settings.SongBounce;
        if (Settings.CoverBackground != _coverBackground) { _coverBackground = Settings.CoverBackground; UpdateCoverBackdrop(); }
        _pillProgress = Settings.PillProgress;
        _shrinkMode = Settings.ShrinkOver;
        if (IsLoaded) _windowUnder = CheckWindowUnder();
        if (Settings.Position != _position) MoveTo(Settings.Position);
        if (Settings.Dock != _dock) SetDock(Settings.Dock);
        if (Settings.Screen != _screenMode) { _screenMode = Settings.Screen; if (_screenMode == ScreenMode.Main) MoveToScreen(Native.PrimaryMonitor()); }
        if (IsLoaded) UpdateCompact();
        if (!_songPopup) _songShowUntil = default;
        if (PillSize != Settings.PillSize) PillSize = Settings.PillSize;

        var hidden = Settings.HiddenWidgets;
        var visible = SettingsWindow.Ordered(_allWidgets).Where(w => !hidden.Contains(w.Title)).ToList();
        if (visible.SequenceEqual(_widgets)) return;

        _widgets = visible;
        BuildToolbar();
        // A widget just hidden in settings closes (but not the Timer, or pages without a toolbar icon).
        if (_openWidget != null && _allWidgets.Contains(_openWidget) && !_widgets.Contains(_openWidget) && _openWidget != _timerWidget)
            OpenWidget(null);
    }

    private void BuildToolbar()
    {
        Toolbar.Children.Clear();
        _toolbarButtons.Clear();

        var style = (Style)FindResource("ToolbarButton");
        foreach (var widget in _widgets)
        {
            var button = new Button { Style = style, Content = widget.Glyph, ToolTip = widget.Title };
            button.Click += (_, _) => OpenWidget(_openWidget == widget ? null : widget); // click again to go back
            if (widget == _openWidget)
            {
                button.SetResourceReference(BackgroundProperty, "SubtleFill");
                button.SetResourceReference(ForegroundProperty, "AccentBrush");
            }
            _toolbarButtons[widget] = button;
            Toolbar.Children.Add(button);
        }
    }

    /// <summary>Shows a widget in place of the media card, or the media card when <paramref name="widget"/> is null.</summary>
    private void OpenWidget(IIslandWidget? widget)
    {
        if (_openWidget == widget) return;

        _openWidget?.OnClosed();
        _openWidget = widget;

        // Highlight the open widget's toolbar icon.
        foreach (var (w, button) in _toolbarButtons)
        {
            if (w == widget)
            {
                button.SetResourceReference(BackgroundProperty, "SubtleFill");
                button.SetResourceReference(ForegroundProperty, "AccentBrush");
            }
            else
            {
                button.ClearValue(BackgroundProperty);
                button.ClearValue(ForegroundProperty);
            }
        }

        if (widget != null)
        {
            WidgetTitle.Text = widget.Title;
            WidgetHost.Content = widget;
            if (_expanded) widget.OnOpened();
        }
        ShowPage(widget == null ? MediaPage : WidgetPage, widget == null ? WidgetPage : MediaPage);
        FitExpandedHeight();
        UpdateKeyboardMode();
    }

    private static void ShowPage(FrameworkElement show, FrameworkElement hide)
    {
        hide.BeginAnimation(OpacityProperty, null);
        hide.Opacity = 0;
        hide.Visibility = Visibility.Collapsed;

        show.Visibility = Visibility.Visible;
        show.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    private void Back_Click(object sender, RoutedEventArgs e) => OpenWidget(null);

    private void OnTimerChanged()
    {
        if (!_timerWidget.IsActive)
        {
            Flash.BeginAnimation(OpacityProperty, null);
            Flash.Opacity = 0;
        }
        UpdateCompact();
    }

    private void OnTimerFinished()
    {
        var length = _timerWidget.Timer.Duration;
        string what = length.TotalMinutes >= 1 ? $"{length.TotalMinutes:0.#} min" : $"{length.TotalSeconds:0} sec";
        // The notification brings its own sound; fall back to the system sound if Windows refused it.
        if (!Notifications.Show("Timer done", $"Your {what} timer has finished."))
            SystemSounds.Exclamation.Play();

        Flash.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 0.3, TimeSpan.FromMilliseconds(350))
        {
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(3),
        });
        _holdOpenUntil = DateTime.Now.AddSeconds(6);
        UpdateVisibility(); // shows through a fullscreen app for the alert
        if (_expanded) OpenWidget(_timerWidget);
        else SetExpanded(true);
    }
}
