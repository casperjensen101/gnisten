namespace Gnisten;

public enum SwipeDirection { Left, Right, Up, Down }

/// <summary>What a swipe on the collapsed pill does. Chosen per direction in Settings.</summary>
public enum SwipeAction
{
    None,
    PlayPause,
    NextTrack,
    PreviousTrack,
    VolumeUp,
    VolumeDown,
    Mute,
    OpenIsland,
    OpenTimer,
    OpenSound,
    OpenSystem,
    OpenNotes,
    DoNotDisturb,
    DarkMode,
    OpenSettings,
}

internal static class Swipes
{
    public static readonly SwipeDirection[] Directions = [SwipeDirection.Left, SwipeDirection.Right, SwipeDirection.Up, SwipeDirection.Down];

    /// <summary>Out of the box: flick through songs sideways, pull down to open, push up to play or pause.</summary>
    public static SwipeAction Default(SwipeDirection direction) => direction switch
    {
        SwipeDirection.Left => SwipeAction.NextTrack,
        SwipeDirection.Right => SwipeAction.PreviousTrack,
        SwipeDirection.Up => SwipeAction.PlayPause,
        _ => SwipeAction.OpenIsland,
    };

    public static string Label(SwipeAction action) => action switch
    {
        SwipeAction.None => "Nothing",
        SwipeAction.PlayPause => "Play / pause",
        SwipeAction.NextTrack => "Next song",
        SwipeAction.PreviousTrack => "Previous song",
        SwipeAction.VolumeUp => "Volume up",
        SwipeAction.VolumeDown => "Volume down",
        SwipeAction.Mute => "Mute / unmute",
        SwipeAction.OpenIsland => "Open the island",
        SwipeAction.OpenTimer => "Open Timer",
        SwipeAction.OpenSound => "Open Sound",
        SwipeAction.OpenSystem => "Open System",
        SwipeAction.OpenNotes => "Open Notes",
        SwipeAction.DoNotDisturb => "Do not disturb on / off",
        SwipeAction.DarkMode => "Dark mode on / off",
        SwipeAction.OpenSettings => "Open settings",
        _ => action.ToString(),
    };

    public static string Label(SwipeDirection direction) => direction switch
    {
        SwipeDirection.Left => "Swipe left",
        SwipeDirection.Right => "Swipe right",
        SwipeDirection.Up => "Swipe up",
        _ => "Swipe down",
    };

    public static string Glyph(SwipeDirection direction) => direction switch
    {
        SwipeDirection.Left => "\uE72B",
        SwipeDirection.Right => "\uE72A",
        SwipeDirection.Up => "\uE74A",
        _ => "\uE74B",
    };
}
