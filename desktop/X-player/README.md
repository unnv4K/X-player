# X-player for Windows

Windows desktop companion/port maintained in this repository alongside the original Rainy-player project.

## Build

- Windows x64
- .NET 8 SDK

```powershell
dotnet publish desktop/X-player/X-player.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

GitHub Actions builds the app when files in `desktop/X-player/` change and uploads the Windows x64 output as an artifact.

## Current features

- Local audio library and metadata
- Playlists, search, favourites and listening history
- Playback queue with reordering
- Shuffle and repeat modes
- Five-band equalizer with presets and bypass
- Mini-player, visualizer and synchronized local LRC lyrics
- Playback position, volume and output-device selection
- Library and settings persistence

## Attribution

The original Rainy-player project was created by **Kirich360**: https://github.com/Kirich360/Rainy-player

This Windows port is a separate desktop implementation. The repository owner states that Kirich360 gave permission to modify and build on the shared project. Original upstream files and history are retained; the desktop implementation is in `desktop/X-player/`.

This README does not change or replace the upstream project's license. See the upstream repository for its licensing terms.
