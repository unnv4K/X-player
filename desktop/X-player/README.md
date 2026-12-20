# X-player for Windows

X-player is the Windows desktop port of Kirich360's Rainy-player. The desktop app hosts the **original Rainy-player web application** from the repository root \`index.html\` inside Microsoft Edge WebView2. It does not reimplement the playback engine or replace the original UI with a second player.

## Architecture

- Original Rainy-player HTML, CSS and JavaScript remain the source of truth.
- WebView2 provides the Windows desktop runtime.
- The original IndexedDB library is persisted in the X-player WebView2 profile under \`%LOCALAPPDATA%\\X-player\\WebView2\`.
- The original JSZip backup feature is bundled locally.
- Mini-player mode keeps the same WebView and audio elements alive, so playback, queue, EQ and seek state are shared instead of being recreated in a second window.
- Windows media play/pause, next and previous keys are forwarded to the original player.

## Build

Requirements: Windows 10/11, .NET 8 SDK, Node.js 20+, and Microsoft Edge WebView2 Runtime.

\`\`\`powershell
npm install --no-save --package-lock=false jszip@3.10.1
New-Item -ItemType Directory -Force desktop/X-player/www | Out-Null
Copy-Item node_modules/jszip/dist/jszip.min.js desktop/X-player/www/jszip.min.js
dotnet publish desktop/X-player/X-player.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
\`\`\`

The HTML and JSZip library are embedded into the executable and extracted to the app's local data folder on launch. The resulting Windows build remains a single EXE.

## Original player features retained

The desktop port uses the original implementation, including local audio import, IndexedDB library, playlists, favorites, listening history, playback queue, shuffle/repeat, five-band EQ, presets, crossfade, speed control, visualizer, synchronized lyrics, themes, wallpaper/effects and backup/restore.

Android-only Capacitor services (device-wide media scan and Android notification integration) are not fabricated on Windows. Local files can be imported through the original file picker.

## Attribution

Original project: [Kirich360/Rainy-player](https://github.com/Kirich360/Rainy-player).

The repository owner states that Kirich360 gave permission to modify and build on the shared project. Original project files and history are retained. The upstream license remains authoritative.
