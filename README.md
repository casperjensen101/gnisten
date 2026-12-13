# Gnisten

**Gnisten** (Danish: *"the spark"*) is a floating island for Windows: a small black pill at the top of your screen that shows what's playing and opens into a card with controls and handy widgets when you hover it.

It uses only what's built into Windows and .NET: no third-party libraries.

<p align="center">
  <img src="docs/screenshots/card.png" width="444" alt="The open island: the song's cover, title, progress and playback controls">
</p>

<p align="center">
  <img src="docs/screenshots/pill.png" width="370" alt="The closed pill with a visualizer, the song name, the time and the date">
  <img src="docs/screenshots/pill-cover.png" width="372" alt="The closed pill showing the song's cover instead of the visualizer">
</p>

## Features

- **Music at a glance**: a live audio visualizer or the song's cover, with the song name if you like. Hover to see the cover, title, progress and playback controls. Works with any app that shows up in Windows' media controls (Spotify, browsers, …).
- **Widgets** in the open island: Timer, Sound (volume per app), System (CPU, memory, network), Notes, Shelf (keep files handy, drag them out again), Clipboard (your last few copies), Launch (pin apps and links) and Colours (pick a colour from anywhere on screen).
- **Little popups** in the pill: song changes, volume, things you copy.
- **Extra info** on the right of the pill: date, CPU, memory, download speed, battery or volume.
- **Gestures**: swipe on the pill to skip songs, scroll over it to change the volume.
- **Keyboard shortcuts** that work in any app (Win + Alt + I opens the island, Win + Alt + Space plays or pauses, …), all changeable.
- **Your look**: three sizes, left, middle or right, floating or attached to the top edge, a glow in the colour of the cover art, and it shrinks to a thin line over apps if you want.
- **Several monitors**: it can follow your mouse to the screen you're using.
- It hides itself over fullscreen videos and games.

### Widgets

<p align="center">
  <img src="docs/screenshots/system.png" width="444" alt="The System widget: CPU, memory and network with small graphs">
  <img src="docs/screenshots/timer.png" width="444" alt="The Timer widget with quick presets">
</p>

<p align="center">
  <img src="docs/screenshots/settings.png" width="444" alt="Settings inside the island">
</p>

*The screenshots use a made-up demo song. To make new ones, run `Gnisten.exe --snapshot <folder>`.*

## Requirements

- Windows 10 (version 2004 or newer) or Windows 11
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)

## Building

```
dotnet build
```

The app is then in `src\Gnisten\bin\Debug\net10.0-windows10.0.22621.0\Gnisten.exe`. You can also open `Gnisten.sln` in Visual Studio.

### Project layout

| Folder | What's in it |
|---|---|
| `src/Gnisten/Views` | The island and the settings window |
| `src/Gnisten/Widgets` | The widgets in the open island |
| `src/Gnisten/Services` | Media, timer, settings, shortcuts and notifications |
| `src/Gnisten/Audio` | The visualizer and volume, via Windows' Core Audio |
| `src/Gnisten/Interop` | Calls into Windows (window placement, monitors, …) |
| `src/Gnisten/Theme` | Colours and styles |
| `src/Gnisten/Controls` | Small reusable controls |
| `tools` | Script that draws the app icon |
| `docs/screenshots` | The images in this README |

## License

Gnisten — a floating island for Windows
Copyright (C) 2026 casperjensen101

This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version.

This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the [GNU General Public License](LICENSE) for more details.

The name "Gnisten" and the Gnisten logo are not covered by this license.
