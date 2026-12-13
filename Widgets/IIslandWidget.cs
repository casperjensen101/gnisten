namespace Gnisten.Widgets;

/// <summary>
/// A widget that opens inside the expanded island. Implement this on a UserControl and add an
/// instance to the list in IslandWindow to get a toolbar icon for it.
/// </summary>
public interface IIslandWidget
{
    /// <summary>Shown in the widget's header and as the toolbar icon's tooltip.</summary>
    string Title { get; }

    /// <summary>Segoe Fluent Icons glyph for the toolbar icon.</summary>
    string Glyph { get; }

    /// <summary>
    /// The widget takes typing (e.g. a text box). The island normally never takes focus from the
    /// app you're using; while such a widget is open, clicking it lets the island take keyboard focus.
    /// </summary>
    bool NeedsKeyboard => false;

    /// <summary>
    /// Height the widget wants (width is fixed at 352). The island resizes to fit and re-reads this
    /// every tick, so a widget can grow or shrink with its content.
    /// </summary>
    double ContentHeight { get; }

    /// <summary>Called every 250 ms for as long as the app runs, open or not.</summary>
    void Tick() { }

    /// <summary>The widget became visible (opened, or the island expanded while it was open).</summary>
    void OnOpened() { }

    /// <summary>The widget is no longer visible.</summary>
    void OnClosed() { }
}
