using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Gnisten.Widgets;

/// <summary>A quick scratchpad. Saves itself to %AppData%\Gnisten\notes.txt as you type.</summary>
public partial class NotesWidget : UserControl, IIslandWidget
{
    public string Title => "Notes";
    public string Glyph => "\uE70B";
    public double ContentHeight => 96;
    public bool NeedsKeyboard => true;

    private static readonly string NotesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Gnisten", "notes.txt");

    private readonly DispatcherTimer _saveDelay = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _dirty;

    public NotesWidget()
    {
        InitializeComponent();
        try { if (File.Exists(NotesPath)) NotesBox.Text = File.ReadAllText(NotesPath); } catch { }
        _dirty = false;
        UpdatePlaceholder();
        _saveDelay.Tick += (_, _) => Save();
    }

    public void OnClosed() => Save();

    private void NotesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _dirty = true;
        UpdatePlaceholder();
        _saveDelay.Stop();
        _saveDelay.Start(); // save half a second after the last keystroke
    }

    private void NotesBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => Save();

    private void UpdatePlaceholder() =>
        Placeholder.Visibility = string.IsNullOrEmpty(NotesBox.Text) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Fades a short status in the corner in, holds it, then fades it out.</summary>
    private void ShowStatus(string text)
    {
        SavedText.Text = text;
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1400))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1900))));
        SavedText.BeginAnimation(OpacityProperty, fade);
    }

    public void Save()
    {
        _saveDelay.Stop();
        if (!_dirty) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(NotesPath)!);
            File.WriteAllText(NotesPath, NotesBox.Text);
            _dirty = false;
            ShowStatus("Saved");
        }
        catch
        {
            ShowStatus("Couldn't save");
            // Keep _dirty so the next change or close tries again.
        }
    }
}
