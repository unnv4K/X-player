# X-player for Windows

X-player is the Windows desktop fork of Kirich360's Rainy-player, with a dedicated Windows shell and platform integration. The desktop app hosts the **original Rainy-player web application** from the repository root \`index.html\` inside Microsoft Edge WebView2. The original playback engine, queue, playlists, equalizer, visualizer and player UI remain the source of truth.

## Windows desktop integration

- First launch requires choosing a music folder. The selected folder is remembered in \`%LOCALAPPDATA%\\X-player\\music-folder.txt\`.
- X-player scans supported audio files in that folder and its subfolders: MP3, FLAC, M4A/M4B, AAC, OGG/OGA, OPUS, WAV, WMA, APE and AIFF. Actual playback depends on codecs available in the installed WebView2/Windows media stack; a file can be indexed even if the decoder cannot play it.
- Audio is read from the chosen folder through WebView2 and stored in the original Rainy IndexedDB library for playback and playlists.
- The track editor writes title, artist and embedded cover art back into the original audio file using TagLibSharp. Files must be writable.
- The selected folder can be changed with the **ВЫБРАТЬ ПАПКУ** button.
- Scan and import failures are written to `%LOCALAPPDATA%\\X-player\\diagnostics.log`; open the log with the **ОТЛАДКА** button in the top bar.
- Mini-player mode keeps the same WebView and audio elements alive, so playback, queue, EQ and seek state are shared.
- Closing the main window hides X-player in the Windows notification area; audio continues until **Полностью выйти** is selected from the tray menu.
- Custom albums can be created alongside playlists; both support track collections and custom cover artwork.
- Weather effects use independent rain, snow and star layers; particle speed controls snowfall as well as rain and stars.
- The graphite/silver visualizer and playback controls use clear active-state styling for shuffle and repeat.
- Russian, English and Ukrainian interface languages are available.
- The Windows executable has a generated silver X-player icon.

## Storage

The WebView2 profile and IndexedDB library are stored under \`%LOCALAPPDATA%\\X-player\\WebView2\`. Folder selection is stored separately. Changing the music folder replaces folder-managed entries from the previous folder; manually imported tracks remain in the library.

## Build

Requirements: Windows 10/11, .NET 8 SDK, Node.js 20+, Python 3, and Microsoft Edge WebView2 Runtime.

\`\`\`powershell
npm install --no-save --package-lock=false jszip@3.10.1
New-Item -ItemType Directory -Force desktop/X-player/www | Out-Null
Copy-Item node_modules/jszip/dist/jszip.min.js desktop/X-player/www/jszip.min.js
python -m pip install pillow
python desktop/X-player/build-icon.py
dotnet publish desktop/X-player/X-player.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
\`\`\`

The HTML, JSZip library and app icon are bundled into the Windows build. Microsoft Edge WebView2 Runtime is required on the target PC.

## Original player features retained

The desktop port uses the original implementation, including local audio library, playlists, favorites, listening history, playback queue, shuffle/repeat, five-band EQ, presets, crossfade, speed control, visualizer, synchronized lyrics, themes and backup/restore.

Android-only Capacitor services (device-wide media scan and Android notification integration) are not fabricated on Windows.

## Attribution

Original project: [Kirich360/Rainy-player](https://github.com/Kirich360/Rainy-player).

The repository owner states that Kirich360 gave permission to modify and build on the shared project. Original project files and history are retained. The upstream license remains authoritative.
