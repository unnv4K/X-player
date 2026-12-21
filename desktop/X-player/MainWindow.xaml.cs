using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Input;

namespace XPlayer;

public partial class MainWindow : Window
{
    private const string VirtualHost = "xplayer.local";
    private readonly string appDataRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X-player");
    private string? musicRoot;
    private TcpListener? mediaServer;
    private int mediaServerPort;
    private bool miniMode;
    private MiniPlayerWindow? miniWindow;
    private System.Windows.Threading.DispatcherTimer? miniStateTimer;
    private bool miniStateUpdatePending;
    private string? miniLastTrackKey;
    private string? miniCoverData;
    private bool folderPrompted;
    private bool folderDialogOpen;
    private readonly string diagnosticsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X-player", "diagnostics.log");
    private System.Windows.Forms.NotifyIcon? trayIcon;
    private bool allowExit;

    public MainWindow() => InitializeComponent();

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (allowExit) return;
        e.Cancel = true;
        EnsureTrayIcon();
        Hide();
        trayIcon!.ShowBalloonTip(1400, "X-player", "Музыка продолжает играть в фоне.", System.Windows.Forms.ToolTipIcon.Info);
    }

    private void EnsureTrayIcon()
    {
        if (trayIcon is not null) { trayIcon.Visible = true; return; }
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Открыть X-player", null, (_, _) => Dispatcher.Invoke(ShowFromTray));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Полностью выйти", null, (_, _) => Dispatcher.Invoke(ExitApplication));
        var icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "")
                   ?? System.Drawing.SystemIcons.Application;
        trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "X-player — музыка играет",
            Icon = icon,
            ContextMenuStrip = menu,
            Visible = true
        };
        trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowFromTray);
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        if (miniMode) _ = ExitMiniModeAsync();
    }

    private void ExitApplication()
    {
        allowExit = true;
        if (trayIcon is not null)
        {
            trayIcon.Visible = false;
            trayIcon.Dispose();
            trayIcon = null;
        }
        mediaServer?.Stop();
        System.Windows.Application.Current.Shutdown();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            string assetsFolder = ExtractAssets();
            string webViewData = Path.Combine(appDataRoot, "WebView2");
            Directory.CreateDirectory(webViewData);

            CoreWebView2Environment environment =
                await CoreWebView2Environment.CreateAsync(null, webViewData);
            await Browser.EnsureCoreWebView2Async(environment);

            CoreWebView2 core = Browser.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.WebMessageReceived += Core_WebMessageReceived;
            core.NavigationCompleted += Core_NavigationCompleted;
            core.AddWebResourceRequestedFilter("https://xplayer.local/*",
                CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += Core_WebResourceRequested;
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost, assetsFolder, CoreWebView2HostResourceAccessKind.Allow);

            string saved = Path.Combine(appDataRoot, "music-folder.txt");
            if (File.Exists(saved))
            {
                string candidate = (await File.ReadAllTextAsync(saved)).Trim();
                if (Directory.Exists(candidate)) musicRoot = candidate;
            }
            await StartMediaServerAsync();
            Browser.Source = new Uri($"https://{VirtualHost}/index.html");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this,
                "Не удалось запустить X-player.\n\n" +
                "Проверь, установлен ли Microsoft Edge WebView2 Runtime.\n\n" + ex.Message,
                "X-player — ошибка запуска", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private string ExtractAssets()
    {
        string folder = Path.Combine(appDataRoot, "www");
        Directory.CreateDirectory(folder);
        Assembly assembly = Assembly.GetExecutingAssembly();
        ExtractResource(assembly, "XPlayer.Assets.index.html", Path.Combine(folder, "index.html"));
        ExtractResource(assembly, "XPlayer.Assets.jszip.min.js", Path.Combine(folder, "jszip.min.js"));
        return folder;
    }

    private static void ExtractResource(Assembly assembly, string resourceName, string destination)
    {
        using Stream source = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"В сборке отсутствует ресурс {resourceName}.");
        using FileStream target = File.Create(destination);
        source.CopyTo(target);
    }

    private async void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess || Browser.CoreWebView2 is null) return;
        await ApplyDesktopPresentationAsync();
        if (miniMode) await ApplyMiniPresentationAsync();

        if (!folderPrompted)
        {
            folderPrompted = true;
            if (musicRoot is not null) await SendFolderIndexAsync();
            else await PickMusicFolderAsync();
        }
    }

    private async Task ApplyDesktopPresentationAsync()
    {
        const string script = """
        (() => {
          if (!document.getElementById('xplayer-desktop-style')) {
            const style = document.createElement('style');
            style.id = 'xplayer-desktop-style';
            style.textContent = [
              "html, body { min-height:100%; }",
              "body { background:#090d14 !important; }",
              "#app { width:calc(100% - 48px) !important; max-width:1320px !important; margin:0 auto !important; padding:24px 30px !important; gap:18px !important; }",
              "#pager { width:100% !important; min-width:0 !important; }",
              ".top { justify-content:flex-end !important; } .top h1 { display:none !important; }",
              ".top { padding:8px 4px 14px; border-bottom:1px solid #ffffff16; }",
              ".top h1 { font-size:25px !important; letter-spacing:-.6px !important; }",
              ".card { border-radius:18px !important; background:linear-gradient(145deg,#172131ee,#101722ee) !important; border-color:#ffffff18 !important; }",
              ".tabs { max-width:560px; margin:0 auto; }",
              "#pager { min-height:420px; }",
              "#list,#list2 { overscroll-behavior:contain; }",
              ".row { padding:8px 12px !important; border-radius:12px !important; }",
              ".row:hover { background:#202c3c !important; }",
              "#rain { opacity:.58; }",
              "@media (min-width:1000px) { #app { min-height:100vh; } .pg { gap:16px; } .card { padding:18px 20px; } }",
              "#list, #list2 { overscroll-behavior:contain; }"
            ].join("\n");
            style.textContent += [
              ":root { --bg:#151a1e !important; --card:rgba(105,119,128,.34) !important; --ac:#d8e0e5 !important; --ac2:#8797a0 !important; --tx:#f4f7f8 !important; --mu:#b5c0c6 !important; --ln:rgba(235,243,247,.25) !important; }",
              "html,body { background:#151a1e !important; color:#f1f5f7 !important; }",
              "body { background:radial-gradient(ellipse at 16% 0%,rgba(214,228,235,.20),transparent 40%),radial-gradient(ellipse at 88% 82%,rgba(132,157,170,.17),transparent 44%),linear-gradient(145deg,#20282d,#11171b 60%,#1b2328) !important; }",
              "#app { isolation:isolate; }",
              ".card,#bx,.tabs,.row,#q,#q2,#sortb,.chip,.imp { background:linear-gradient(145deg,rgba(133,150,160,.31),rgba(48,59,66,.48)) !important; border:1px solid rgba(235,243,247,.25) !important; box-shadow:inset 0 1px 0 rgba(255,255,255,.18),0 14px 34px rgba(0,0,0,.19) !important; backdrop-filter:blur(28px) saturate(165%) !important; -webkit-backdrop-filter:blur(28px) saturate(165%) !important; }",
              ".card { border-radius:20px !important; }",
              ".row { border-radius:13px !important; transition:background .2s,border-color .2s,transform .2s !important; }",
              ".row:hover { background:linear-gradient(145deg,rgba(163,180,190,.34),rgba(65,79,87,.54)) !important; border-color:rgba(239,246,249,.42) !important; }",
              ".row.on { border-color:rgba(220,229,234,.48) !important; box-shadow:inset 0 0 0 1px rgba(220,229,234,.10),0 0 22px rgba(190,202,210,.10) !important; }",
              "button { color:#f0f4f6 !important; border-color:rgba(235,243,247,.25) !important; background:linear-gradient(145deg,rgba(142,158,168,.32),rgba(48,60,67,.48)) !important; box-shadow:inset 0 1px 0 rgba(255,255,255,.18),0 5px 14px rgba(0,0,0,.14); }",
              "button:hover { border-color:rgba(245,250,252,.48) !important; background:linear-gradient(145deg,rgba(177,192,201,.40),rgba(68,82,90,.56)) !important; }",
              ".ctl .big,.tabs button.on,#bx .pr,.bar label,.chip.on { color:#171a1c !important; background:linear-gradient(145deg,#e1e5e7 0%,#aeb7bd 45%,#737e85 100%) !important; border:1px solid rgba(255,255,255,.48) !important; box-shadow:inset 0 1px 0 rgba(255,255,255,.75),0 8px 24px rgba(0,0,0,.38) !important; }",
              ".ctl .big { text-shadow:0 1px rgba(255,255,255,.35); }",
              ".tabs { padding:5px !important; }",
              ".tabs::before { background:linear-gradient(145deg,#dce1e4,#7e8990) !important; box-shadow:inset 0 1px 0 #ffffffa6,0 4px 12px #0006 !important; }",
              ".tabs button.on { color:#171a1c !important; }",
              "#cov,.th,#ec { background-color:rgba(176,192,201,.20) !important; border:1px solid rgba(238,246,250,.28) !important; box-shadow:inset 0 1px 0 rgba(255,255,255,.18),0 8px 20px rgba(0,0,0,.22) !important; } #cov.no-cover,.th.no-cover,#ec.no-cover { background:linear-gradient(145deg,rgba(235,243,247,.90),rgba(126,148,160,.68)) center/cover !important; color:#26343b !important; }",
              "#fp #cov { box-shadow:0 18px 44px rgba(0,0,0,.48),inset 0 1px 0 rgba(255,255,255,.14) !important; }",
              "#bx { background:linear-gradient(145deg,rgba(91,108,117,.90),rgba(30,40,46,.92)) !important; border-color:rgba(239,246,249,.30) !important; backdrop-filter:blur(30px) saturate(160%) !important; }",
              "#bx h4,.top h1 span { color:#c7cfd4 !important; }",
              "input[type=range],#bx input.rgw { accent-color:#b9c2c8 !important; }",
              "#q:focus,#q2:focus,#bx input:not([type=file]):not([type=range]):not([type=color]):focus { border-color:rgba(220,230,235,.52) !important; box-shadow:0 0 0 3px rgba(190,202,210,.10) !important; }",
              ".toast { background:rgba(35,40,43,.94) !important; border-color:rgba(220,230,235,.32) !important; backdrop-filter:blur(18px) !important; }",
              "#glow { background:radial-gradient(120% 95% at 50% -12%,rgba(210,220,226,.14),rgba(130,142,150,.06) 46%,transparent 74%) !important; }",
              "#glow::after { background:linear-gradient(100deg,transparent 18%,rgba(225,233,238,.07) 46%,transparent 74%) !important; }",
              ".sep { background:rgba(220,228,233,.14) !important; }",
              "::selection { background:rgba(200,210,216,.30); color:#fff; }",
              "body.weather-rain { background:radial-gradient(ellipse at 18% 0%,rgba(180,195,205,.18),transparent 40%),radial-gradient(ellipse at 85% 78%,rgba(95,125,145,.16),transparent 44%),linear-gradient(145deg,#1a2024,#0d1114 60%,#1a2024) !important; }",
              "body.weather-snow { background:radial-gradient(ellipse at 50% 0%,rgba(220,232,240,.20),transparent 42%),radial-gradient(ellipse at 82% 86%,rgba(140,160,174,.15),transparent 46%),linear-gradient(145deg,#1b2024,#101417 58%,#1b2024) !important; }",
              "body.weather-stars { background:radial-gradient(ellipse at 18% 0%,rgba(170,190,210,.16),transparent 42%),radial-gradient(ellipse at 88% 82%,rgba(100,130,155,.17),transparent 46%),linear-gradient(145deg,#151b21,#0c1116 60%,#171d23) !important; }",
              "#shuf.on,#mshuf.on,#rep.on,#mrep.on { color:#fff !important; border:1px solid rgba(235,242,246,.72) !important; background:linear-gradient(145deg,#89969e,#48535a) !important; box-shadow:inset 0 1px 0 rgba(255,255,255,.42),0 0 0 3px rgba(205,216,222,.10),0 5px 16px rgba(0,0,0,.24) !important; }",
              "#shuf.on::after,#mshuf.on::after { content:attr(data-mode); position:absolute;right:-5px;bottom:-5px;min-width:17px;height:15px;padding:0 3px;border-radius:8px;background:#dce3e7;color:#15191c;font-size:8px;font-weight:800;line-height:15px;text-align:center;letter-spacing:-.3px; }",
              "#shuf,#mshuf,#rep,#mrep { position:relative !important; }",
              "#rep.on::after,#mrep.on::after { content:attr(data-mode); position:absolute;right:-5px;bottom:-5px;min-width:15px;height:15px;padding:0 3px;border-radius:8px;background:#dce3e7;color:#15191c;font-size:8px;font-weight:800;line-height:15px;text-align:center;letter-spacing:-.3px; }"
            ].join("\n");
            document.head.appendChild(style);
          }
          document.title = 'X-player';
          const brand = document.querySelector('.top h1');
          if (brand) brand.innerHTML = '<span style="color:#e8edf5">X</span>-player';
          const welcome = document.querySelectorAll('#wel p');
          if (welcome[0]) welcome[0].textContent = 'Выбери папку с музыкой — X-player добавит треки в библиотеку.';
          if (welcome[1]) welcome[1].textContent = 'Форк Rainy-player: библиотека, плейлисты, очередь, эквалайзер, визуализатор и тексты песен — в полноценном Windows-интерфейсе.';
          if (welcome[2]) welcome[2].textContent = 'Теги и обложки можно сохранять прямо в аудиофайлы.';
          const start = document.getElementById('wstart');
          if (start) start.textContent = 'Начать';
        })();
        """;
        await Browser.CoreWebView2.ExecuteScriptAsync(script);
    }

    private async Task ApplyMiniPresentationAsync()
    {
        const string script = """
        (() => {
          if (!document.getElementById('xplayer-mini-style')) {
            const style = document.createElement('style');
            style.id = 'xplayer-mini-style';
            style.textContent = [
              "html,body { height:100% !important; min-height:0 !important; overflow:hidden !important; background:transparent !important; }",
              "body { margin:0 !important; padding:3px !important; background:transparent !important; }",
              "#app { height:100% !important; max-width:none !important; margin:0 !important; padding:0 !important; display:flex !important; align-items:stretch !important; }",
              ".top,.tabs,#pager,#fp,#wel,#ov,#wp,#glow,#rain,.ptabs,.fpr,.hint { display:none !important; }",
              "body:before,.top,.brand,.app-title { display:none !important; }",
              "#mini { display:flex !important; position:relative !important; inset:auto !important; flex:1 !important; width:100% !important; height:100% !important; min-width:0 !important; margin:0 !important; padding:4px 5px !important; gap:2px !important; border-radius:999px !important; border:1px solid rgba(255,255,255,.94) !important; outline:1px solid rgba(207,222,230,.38) !important; background:linear-gradient(145deg,rgba(250,253,254,.82),rgba(184,201,210,.56)) !important; box-shadow:inset 0 1px 0 rgba(255,255,255,.98),inset 0 -1px 0 rgba(105,126,137,.12),0 0 0 1px rgba(255,255,255,.18),0 10px 26px rgba(0,0,0,.18) !important; backdrop-filter:blur(36px) saturate(190%) !important; -webkit-backdrop-filter:blur(36px) saturate(190%) !important; animation:none !important; overflow:hidden !important; color:#20272b !important; }",
              "#mini[hidden] { display:none !important; }",
              "#mini #mview { flex:1 1 190px !important; min-width:0 !important; height:100% !important; overflow:hidden !important; }",
              "#mini #mtrack { width:100% !important; transform:none !important; height:100% !important; }",
              "#mini .mc:first-child,#mini .mc:last-child { display:none !important; }",
              "#mini .mc:nth-child(2) { width:100% !important; padding:0 !important; gap:5px !important; }",
              "#mini .th { width:34px !important; height:34px !important; flex:0 0 34px !important; border-radius:12px !important; }",
              "#mini .nm { min-width:0 !important; }",
              "#mini .n { color:#20272b !important; font-size:10px !important; line-height:1.15 !important; font-weight:750 !important; max-width:138px !important; }",
              "#mini .ar { color:#536068 !important; font-size:8px !important; line-height:1.15 !important; max-width:138px !important; }",
              "#mini #meq { margin-top:1px !important; transform:scale(.72); transform-origin:left center; }",
              "#mini #meq i { background:#48555d !important; }",
              "#mini button { flex:0 0 22px !important; width:22px !important; height:22px !important; min-width:22px !important; min-height:22px !important; padding:3px !important; border-radius:50% !important; border:1px solid rgba(255,255,255,.82) !important; background:linear-gradient(145deg,rgba(255,255,255,.78),rgba(164,183,193,.38)) !important; color:#29343a !important; box-shadow:inset 0 1px 0 rgba(255,255,255,.92),0 2px 5px rgba(42,52,59,.12) !important; }",
              "#mini #mpp { flex-basis:28px !important; width:28px !important; height:28px !important; min-width:28px !important; min-height:28px !important; background:linear-gradient(145deg,#46545c,#20282d) !important; color:#f5f7f8 !important; border-color:rgba(255,255,255,.76) !important; }",
              "#mini button.on { color:#172026 !important; border-color:rgba(255,255,255,.94) !important; background:linear-gradient(145deg,rgba(255,255,255,.96),rgba(190,207,216,.78)) !important; box-shadow:inset 0 1px 0 #fff,0 0 0 2px rgba(232,243,248,.38),0 3px 8px rgba(0,0,0,.12) !important; }",
              "#mini #mrestore { flex-basis:22px !important;width:22px !important;min-width:22px !important;height:22px !important;min-height:22px !important;font-size:14px !important;font-weight:800 !important;color:#28343a !important; }",
              "#mini #mp { top:auto !important; bottom:0 !important; left:14px !important; right:14px !important; width:auto !important; height:2px !important; opacity:.8 !important; background:linear-gradient(90deg,#52616a,#dce5e9) !important; border-radius:999px !important; }"
            ].join("\n");
            document.head.appendChild(style);
            const mini = document.getElementById('mini');
            if (mini) {
              mini.style.cursor = 'grab';
              mini.addEventListener('pointerdown', event => {
                if (event.button !== 0 || event.target.closest('button')) return;
                window.chrome?.webview?.postMessage({ type: 'mini-drag' });
              }, true);
            }
          }
        })();
        """;
        await Browser.CoreWebView2.ExecuteScriptAsync(script);
    }

    private async Task RemoveMiniPresentationAsync()
    {
        const string script = """(() => document.getElementById('xplayer-mini-style')?.remove())();""";
        if (Browser.CoreWebView2 is not null)
            await Browser.CoreWebView2.ExecuteScriptAsync(script);
    }

    private async void Core_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.WebMessageAsJson == "\"restore\"")
        {
            await ExitMiniModeAsync();
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(e.WebMessageAsJson);
            JsonElement root = doc.RootElement;
            string type = root.TryGetProperty("type", out var ty) ? ty.GetString() ?? "" : "";
            if (type == "mini-drag")
            {
                BeginMiniWindowDrag();
            }
            else if (type == "pick-folder")
            {
                await PickMusicFolderAsync();
            }
            else if (type == "scan-report")
            {
                string message = root.TryGetProperty("message", out var msg) ? msg.GetString() ?? "" : "";
                await LogAsync("WEB IMPORT: " + message);
            }
            else if (type == "js-log")
            {
                string message = root.TryGetProperty("message", out var msg) ? msg.GetString() ?? "" : "";
                await LogAsync("WEBVIEW: " + message);
            }
            else if (type == "write-tags")
            {
                string id = root.GetProperty("id").GetString() ?? "";
                try
                {
                    string key = root.GetProperty("fileKey").GetString() ?? "";
                    string title = root.GetProperty("title").GetString() ?? "";
                    string artist = root.GetProperty("artist").GetString() ?? "";
                    string cover = root.TryGetProperty("cover", out var cv) ? cv.GetString() ?? "" : "";
                    await WriteTagsAsync(key, title, artist, cover);
                    PostMessage(new { type = "tag-result", id, ok = true });
                }
                catch (Exception ex)
                {
                    PostMessage(new { type = "tag-result", id, ok = false, error = ex.Message });
                }
            }
        }
        catch (Exception ex) { await LogAsync("WEB MESSAGE ERROR: " + ex); }
    }

    private void PostMessage(object payload)
    {
        Browser.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(payload));
    }

    private async Task PickMusicFolderAsync()
    {
        if (folderDialogOpen) return;
        folderDialogOpen = true;
        try
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Выбери папку с музыкой",
                Multiselect = false,
                InitialDirectory = musicRoot is not null && Directory.Exists(musicRoot)
                    ? musicRoot : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)
            };
            bool? result = dialog.ShowDialog(this);
            if (result != true) return;

            musicRoot = Path.GetFullPath(dialog.FolderName);
            Directory.CreateDirectory(appDataRoot);
            await File.WriteAllTextAsync(Path.Combine(appDataRoot, "music-folder.txt"), musicRoot);
            FolderButton.Content = "СКАНИРОВАНИЕ…";
            await SendFolderIndexAsync();
        }
        finally
        {
            FolderButton.Content = "ВЫБРАТЬ ПАПКУ";
            folderDialogOpen = false;
        }
    }

    private async Task SendFolderIndexAsync()
    {
        if (musicRoot is null || Browser.CoreWebView2 is null) return;
        var items = new List<object>();
        var errors = new List<string>();
        string[] extensions = [".mp3", ".flac", ".m4a", ".m4b", ".aac", ".ogg", ".oga", ".opus", ".wav", ".wma", ".ape", ".aiff", ".aif"];
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint };
        int candidates = 0;
        bool scanComplete = true;
        try
        {
            foreach (string path in Directory.EnumerateFiles(musicRoot, "*", options))
            {
                if (!extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) continue;
                candidates++;
                string relative = Path.GetRelativePath(musicRoot, path).Replace('\\', '/');
                string title = Path.GetFileNameWithoutExtension(path);
                string artist = "";
                // Prefer the embedded album tag; if absent, use the immediate
                // parent folder (supports both Album/track and Artist/Album/track).
                string album = relative.Contains('/')
                    ? Path.GetFileName(Path.GetDirectoryName(path)) ?? ""
                    : "";
                string cover = "";
                int duration = 0;
                bool tagReadOk = true;
                try
                {
                    using var file = CreateTagFile(path);
                    if (!string.IsNullOrWhiteSpace(file.Tag.Title)) title = file.Tag.Title;
                    artist = file.Tag.Performers?.FirstOrDefault() ?? "";
                    if (!string.IsNullOrWhiteSpace(file.Tag.Album)) album = file.Tag.Album;
                    var picture = file.Tag.Pictures?.FirstOrDefault();
                    if (picture is not null && picture.Data.Count > 0)
                        cover = "data:" + (picture.MimeType ?? "image/jpeg") + ";base64," +
                                Convert.ToBase64String(picture.Data.Data);
                    duration = (int)Math.Max(0, file.Properties.Duration.TotalSeconds);
                }
                catch (Exception ex)
                {
                    tagReadOk = false;
                    string line = Path.GetFileName(path) + " | " + ex.GetType().Name + ": " + ex.Message;
                    errors.Add(line);
                    await LogAsync("TAG READ FALLBACK (track will still be added): " + path + " | " + ex);
                }
                var fileInfo = new FileInfo(path);
                items.Add(new { fileKey = path, path = relative, title, artist, album, cover, duration, tagReadOk, size = fileInfo.Length, lastWriteUtcTicks = fileInfo.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            }
        }
        catch (Exception ex)
        {
            scanComplete = false;
            errors.Add("Ошибка обхода папки: " + ex.Message);
            await LogAsync("ENUMERATION ERROR: " + ex);
        }
        await LogAsync($"SCAN COMPLETE: candidates={candidates}, indexed={items.Count}, errors={errors.Count}, complete={scanComplete}, folder={musicRoot}");
        PostMessage(new { type = "folder-index", root = musicRoot, mediaBaseUrl = $"http://127.0.0.1:{mediaServerPort}", items, scanErrors = errors, candidates, scanComplete });
        FolderButton.Content = $"ТРЕКОВ: {items.Count}";
    }

    private readonly SemaphoreSlim logGate = new(1, 1);

    private async Task LogAsync(string message)
    {
        await logGate.WaitAsync();
        try
        {
            Directory.CreateDirectory(appDataRoot);
            await File.AppendAllTextAsync(diagnosticsPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch { }
        finally
        {
            logGate.Release();
        }
    }

    private static TagLib.File CreateTagFile(string path)
    {
        // Some downloads are MP3 streams saved with an .m4a suffix. Their ID3
        // header is misread as an MP4 atom by TagLib's extension-based parser.
        using var probe = File.OpenRead(path);
        Span<byte> signature = stackalloc byte[3];
        int read = probe.Read(signature);
        if (read == 3 && signature.SequenceEqual("ID3"u8))
            return TagLib.File.Create(path, "audio/mpeg", TagLib.ReadStyle.Average);
        return TagLib.File.Create(path);
    }

    private static bool HasId3Header(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> signature = stackalloc byte[3];
            return stream.Read(signature) == 3 && signature.SequenceEqual("ID3"u8);
        }
        catch { return false; }
    }

    private async Task StartMediaServerAsync()
    {
        if (mediaServer is not null) return;
        mediaServer = new TcpListener(IPAddress.Loopback, 0);
        mediaServer.Start();
        mediaServerPort = ((IPEndPoint)mediaServer.LocalEndpoint).Port;
        await LogAsync($"MEDIA SERVER STARTED: http://127.0.0.1:{mediaServerPort}/");
        _ = Task.Run(async () =>
        {
            while (mediaServer is not null)
            {
                try
                {
                    var client = await mediaServer.AcceptTcpClientAsync();
                    _ = Task.Run(() => HandleMediaClientAsync(client));
                }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) { await LogAsync("MEDIA SERVER ACCEPT ERROR: " + ex); }
            }
        });
    }

    private async Task HandleMediaClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                NetworkStream net = client.GetStream();
                using var headerBuffer = new MemoryStream();
                byte[] chunk = new byte[2048];
                while (headerBuffer.Length < 16384)
                {
                    int read = await net.ReadAsync(chunk);
                    if (read == 0) return;
                    headerBuffer.Write(chunk, 0, read);
                    string probe = Encoding.ASCII.GetString(headerBuffer.ToArray());
                    if (probe.Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                }
                string headers = Encoding.ASCII.GetString(headerBuffer.ToArray());
                string requestLine = headers.Split("\r\n", 2)[0];
                string[] parts = requestLine.Split(' ', 3);
                if (parts.Length < 2) return;
                string method = parts[0].ToUpperInvariant();
                string target = parts[1];
                const string cors = "Access-Control-Allow-Origin: https://xplayer.local\r\nAccess-Control-Allow-Methods: GET, HEAD, OPTIONS\r\nVary: Origin\r\n";
                if (method == "OPTIONS")
                {
                    byte[] empty = Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\n" + cors + "Content-Length: 0\r\nConnection: close\r\n\r\n");
                    await net.WriteAsync(empty);
                    return;
                }
                if (method != "GET" && method != "HEAD")
                {
                    await WriteMediaErrorAsync(net, 405, "Method Not Allowed", cors);
                    return;
                }
                string path = Uri.UnescapeDataString(target.Split('?', 2)[0]).TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                if (!path.StartsWith("music" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || musicRoot is null)
                {
                    await WriteMediaErrorAsync(net, 404, "Not Found", cors);
                    return;
                }
                string relative = path[("music" + Path.DirectorySeparatorChar).Length..];
                string full = Path.GetFullPath(Path.Combine(musicRoot, relative));
                string check = Path.GetRelativePath(musicRoot, full);
                if (check == ".." || check.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(check) || !File.Exists(full))
                {
                    await WriteMediaErrorAsync(net, 404, "Not Found", cors);
                    await LogAsync($"MEDIA SERVER 404: {target}; root={musicRoot}");
                    return;
                }
                var info = new FileInfo(full);
                string mime = HasId3Header(full) ? "audio/mpeg" : Path.GetExtension(full).ToLowerInvariant() switch
                {
                    ".mp3" => "audio/mpeg", ".flac" => "audio/flac", ".m4a" or ".m4b" => "audio/mp4",
                    ".aac" => "audio/aac", ".ogg" or ".oga" or ".opus" => "audio/ogg", ".wav" => "audio/wav",
                    ".wma" => "audio/x-ms-wma", ".ape" => "audio/ape", ".aiff" or ".aif" => "audio/aiff",
                    _ => "application/octet-stream"
                };
                string responseHeaders = "HTTP/1.1 200 OK\r\n" + cors +
                    "Content-Type: " + mime + "\r\nContent-Length: " + info.Length +
                    "\r\nAccept-Ranges: none\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
                await net.WriteAsync(Encoding.ASCII.GetBytes(responseHeaders));
                if (method == "GET")
                {
                    await using var file = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, true);
                    await file.CopyToAsync(net);
                }
                await LogAsync($"MEDIA SERVER 200: {full}; bytes={info.Length}; mime={mime}");
            }
            catch (Exception ex) { await LogAsync("MEDIA SERVER REQUEST ERROR: " + ex); }
        }
    }

    private static async Task WriteMediaErrorAsync(NetworkStream net, int status, string message, string cors)
    {
        byte[] body = Encoding.UTF8.GetBytes(message);
        string response = $"HTTP/1.1 {status} {message}\r\n{cors}Content-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await net.WriteAsync(Encoding.ASCII.GetBytes(response));
        await net.WriteAsync(body);
    }

    private void Core_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var uri = new Uri(e.Request.Uri);
            const string prefix = "/music/";
            // The filter is intentionally host-wide for reliable WebView2 matching.
            // Leave all normal app resources to the virtual-host folder mapping.
            if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;

            _ = LogAsync($"MEDIA REQUEST RECEIVED: {e.Request.Uri}; root={musicRoot ?? "<null>"}");
            if (musicRoot is null)
            {
                e.Response = Browser.CoreWebView2.Environment.CreateWebResourceResponse(
                    null, 503, "Music folder not selected", "Content-Type: text/plain");
                return;
            }

            string relative = Uri.UnescapeDataString(uri.AbsolutePath[prefix.Length..])
                .Replace('/', Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(Path.Combine(musicRoot, relative));
            string relativeCheck = Path.GetRelativePath(musicRoot, full);
            if (relativeCheck == ".." ||
                relativeCheck.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                Path.IsPathRooted(relativeCheck) || !File.Exists(full))
            {
                _ = LogAsync($"MEDIA 404: url={e.Request.Uri}; resolved={full}; folder={musicRoot}; exists={File.Exists(full)}");
                e.Response = Browser.CoreWebView2.Environment.CreateWebResourceResponse(
                    null, 404, "Not Found", "Content-Type: text/plain");
                return;
            }

            string mime = HasId3Header(full) ? "audio/mpeg" : Path.GetExtension(full).ToLowerInvariant() switch
            {
                ".mp3" => "audio/mpeg", ".flac" => "audio/flac", ".m4a" or ".m4b" => "audio/mp4",
                ".aac" => "audio/aac", ".ogg" or ".oga" or ".opus" => "audio/ogg", ".wav" => "audio/wav",
                ".wma" => "audio/x-ms-wma", ".ape" => "audio/ape", ".aiff" or ".aif" => "audio/aiff",
                _ => "application/octet-stream"
            };
            var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            _ = LogAsync($"MEDIA 200: {full}; bytes={stream.Length}; mime={mime}");
            e.Response = Browser.CoreWebView2.Environment.CreateWebResourceResponse(
                stream, 200, "OK",
                "Content-Type: " + mime + "\r\n" +
                "Content-Length: " + stream.Length + "\r\n" +
                "Access-Control-Allow-Origin: https://xplayer.local\r\n" +
                "Cache-Control: no-store\r\n");
        }
        catch (Exception ex)
        {
            _ = LogAsync("MEDIA REQUEST ERROR: " + e.Request.Uri + " | " + ex);
            e.Response = Browser.CoreWebView2.Environment.CreateWebResourceResponse(
                null, 500, "Media request error", "Content-Type: text/plain");
        }
    }

    private async Task WriteTagsAsync(string fileKey, string title, string artist, string cover)
    {
        if (musicRoot is null) throw new InvalidOperationException("Сначала выбери папку с музыкой.");
        string full = Path.GetFullPath(fileKey);
        string relativeCheck = Path.GetRelativePath(musicRoot, full);
        if (relativeCheck == ".." || relativeCheck.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relativeCheck) || !File.Exists(full))
            throw new FileNotFoundException("Исходный аудиофайл не найден.");

        using var file = CreateTagFile(full);
        file.Tag.Title = title;
        file.Tag.Performers = string.IsNullOrWhiteSpace(artist) ? Array.Empty<string>() : [artist];
        if (!string.IsNullOrWhiteSpace(cover) && cover.StartsWith("data:", StringComparison.Ordinal))
        {
            int comma = cover.IndexOf(',');
            if (comma < 0) throw new InvalidDataException("Некорректное изображение обложки.");
            byte[] bytes = Convert.FromBase64String(cover[(comma + 1)..]);
            string mime = cover[5..cover.IndexOf(';')];
            file.Tag.Pictures = [new TagLib.Picture(new TagLib.ByteVector(bytes)) { MimeType = mime }];
        }
        else if (string.IsNullOrEmpty(cover))
        {
            file.Tag.Pictures = Array.Empty<TagLib.IPicture>();
        }
        file.Save();
        await Task.CompletedTask;
    }

    private void Folder_Click(object sender, RoutedEventArgs e) => _ = PickMusicFolderAsync();

    private async void Debug_Click(object sender, RoutedEventArgs e)
    {
        await LogAsync("DIAGNOSTICS OPENED");
        if (!File.Exists(diagnosticsPath)) await File.WriteAllTextAsync(diagnosticsPath, "X-player diagnostics" + Environment.NewLine);
        Process.Start(new ProcessStartInfo { FileName = diagnosticsPath, UseShellExecute = true });
    }

    private async void Mini_Click(object sender, RoutedEventArgs e)
    {
        if (Browser.CoreWebView2 is null || miniMode) return;

        string hasTrack = await Browser.CoreWebView2.ExecuteScriptAsync(
            "String(!!document.getElementById('mini') && !document.getElementById('mini').hidden)");
        if (!string.Equals(hasTrack, "\"true\"", StringComparison.OrdinalIgnoreCase))
        {
            System.Windows.MessageBox.Show(this, "Сначала запусти трек — мини-плееру нужно что-то показывать.",
                "X-player", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        miniMode = true;
        miniLastTrackKey = null;
        miniCoverData = null;
        miniWindow = new MiniPlayerWindow(SendMiniCommand, () => _ = ExitMiniModeAsync());
        miniWindow.Left = SystemParameters.WorkArea.Right - miniWindow.Width - 18;
        miniWindow.Top = SystemParameters.WorkArea.Bottom - miniWindow.Height - 18;
        miniWindow.Closed += (_, _) =>
        {
            miniWindow = null;
            if (miniMode) _ = ExitMiniModeAsync();
        };
        miniWindow.Show();
        Hide();

        miniStateTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        miniStateTimer.Tick += async (_, _) => await UpdateMiniStateAsync();
        miniStateTimer.Start();
        await UpdateMiniStateAsync();
    }

    private void SendMiniCommand(string action)
    {
        if (Browser.CoreWebView2 is null) return;
        string id = action switch
        {
            "shuffle" => "shuf",
            "previous" => "prev",
            "play" => "pp",
            "next" => "next",
            "repeat" => "rep",
            _ => ""
        };
        if (id.Length == 0) return;
        _ = Browser.CoreWebView2.ExecuteScriptAsync($"document.getElementById('{id}')?.click()");
    }

    private async Task UpdateMiniStateAsync()
    {
        if (!miniMode || miniWindow is null || Browser.CoreWebView2 is null || miniStateUpdatePending) return;
        miniStateUpdatePending = true;
        try
        {
            const string script = "JSON.stringify({title:curT?.name||'X-player',artist:curT?.artist||'',playing:!au.paused,shuffle:!!shuf,repeat:rep,trackKey:String(curT?.id||curT?.fileKey||curT?.name||'')})";
            string encoded = await Browser.CoreWebView2.ExecuteScriptAsync(script);
            string? payload = JsonSerializer.Deserialize<string>(encoded);
            if (string.IsNullOrWhiteSpace(payload)) return;
            using JsonDocument doc = JsonDocument.Parse(payload);
            JsonElement state = doc.RootElement;
            string trackKey = state.TryGetProperty("trackKey", out var key) ? key.GetString() ?? "" : "";
            if (!string.Equals(trackKey, miniLastTrackKey, StringComparison.Ordinal))
            {
                miniLastTrackKey = trackKey;
                string coverEncoded = await Browser.CoreWebView2.ExecuteScriptAsync("JSON.stringify(curT?.cover||'')");
                miniCoverData = JsonSerializer.Deserialize<string>(coverEncoded);
            }
            miniWindow?.UpdateState(
                state.TryGetProperty("title", out var title) ? title.GetString() ?? "X-player" : "X-player",
                state.TryGetProperty("artist", out var artist) ? artist.GetString() ?? "" : "",
                state.TryGetProperty("playing", out var playing) && playing.GetBoolean(),
                state.TryGetProperty("shuffle", out var shuffle) && shuffle.GetBoolean(),
                state.TryGetProperty("repeat", out var repeat) ? repeat.GetInt32() : 0,
                miniCoverData);
        }
        catch (Exception ex) { await LogAsync("MINI STATE ERROR: " + ex.Message); }
        finally { miniStateUpdatePending = false; }
    }

    private async Task ExitMiniModeAsync()
    {
        if (!miniMode) return;
        miniMode = false;
        miniStateTimer?.Stop();
        miniStateTimer = null;

        var window = miniWindow;
        miniWindow = null;
        if (window is not null && window.IsVisible) window.Close();

        Show();
        WindowState = WindowState.Normal;
        Activate();
        await Task.CompletedTask;
    }

    private void BeginMiniWindowDrag()
    {
        if (!miniMode) return;
        try
        {
            IntPtr handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            ReleaseCapture();
            SendMessage(handle, 0x00A1, new IntPtr(2), IntPtr.Zero); // WM_NCLBUTTONDOWN / HTCAPTION
        }
        catch (Exception ex) { _ = LogAsync("MINI DRAG ERROR: " + ex.Message); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private void ApplyRoundedMiniRegion()
    {
        try
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            GetWindowRect(handle, out var rect);
            uint dpi = GetDpiForWindow(handle);
            int scale = (int)Math.Max(1, dpi / 96.0);
            int width = Math.Max(1, rect.Right - rect.Left);
            int height = Math.Max(1, rect.Bottom - rect.Top);
            IntPtr region = CreateRoundRectRgn(0, 0, width + 1, height + 1, 72 * scale, 72 * scale);
            if (SetWindowRgn(handle, region, true) == 0) DeleteObject(region);
        }
        catch (Exception ex) { _ = LogAsync("MINI REGION ERROR: " + ex.Message); }
    }

    private void ResetWindowRegion()
    {
        try
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero) SetWindowRgn(handle, IntPtr.Zero, true);
        }
        catch { }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private async void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Browser.CoreWebView2 is null) return;
        string? selector = e.Key switch
        {
            Key.MediaPlayPause => "#pp", Key.MediaNextTrack => "#next",
            Key.MediaPreviousTrack => "#prev", _ => null
        };
        if (selector is null) return;
        e.Handled = true;
        await Browser.CoreWebView2.ExecuteScriptAsync($"document.querySelector('{selector}')?.click()");
    }
}