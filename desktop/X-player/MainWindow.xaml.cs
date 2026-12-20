using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text;
using System.Windows;
using System.Windows.Input;

namespace XPlayer;

public partial class MainWindow : Window
{
    private const string VirtualHost = "xplayer.local";
    private readonly string appDataRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X-player");
    private string? musicRoot;
    private bool miniMode;
    private bool folderPrompted;
    private bool folderDialogOpen;
    private readonly string diagnosticsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X-player", "diagnostics.log");
    private double normalWidth;
    private double normalHeight;

    public MainWindow() => InitializeComponent();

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
            Browser.Source = new Uri($"https://{VirtualHost}/index.html");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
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
              "#app { width:min(100%,1180px) !important; max-width:1180px !important; padding:22px 26px !important; gap:16px !important; }",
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
            ].join("\\n");
            document.head.appendChild(style);
          }
          document.title = 'X-player';
          const brand = document.querySelector('.top h1');
          if (brand) brand.innerHTML = '<span style="color:#e8edf5">X</span>-player <small style="font-size:10px;color:#8291a6;letter-spacing:1.2px;margin-left:8px">DESKTOP EDITION</small>';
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
              "html, body { height:100% !important; min-height:0 !important; overflow:hidden !important; background:transparent !important; }",
              "#app { height:100% !important; max-width:none !important; margin:0 !important; padding:0 !important; display:block !important; }",
              ".top, .tabs, #pager { display:none !important; }",
              "#mini { display:flex !important; position:relative !important; inset:auto !important; width:100% !important; height:100% !important; margin:0 !important; padding:6px 8px !important; border-radius:12px !important; border:1px solid #53627a !important; background:#141c29 !important; animation:none !important; }",
              "#mini[hidden] { display:none !important; }",
              "#mini #mview { min-width:0 !important; }",
              "#mini .th { width:46px !important; height:46px !important; }",
              "#mini button { min-width:38px; min-height:38px; }",
              "#fp, #wel, #ov, #wp, #glow, #rain { display:none !important; }"
            ].join("\\n");
            document.head.appendChild(style);
            const mini = document.getElementById('mini');
            if (mini) mini.addEventListener('click', event => {
              if (event.target.closest('button')) return;
              event.stopImmediatePropagation();
              window.chrome?.webview?.postMessage('restore');
            }, true);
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
            if (type == "pick-folder")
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
                string cover = "";
                int duration = 0;
                bool tagReadOk = true;
                try
                {
                    using var file = CreateTagFile(path);
                    if (!string.IsNullOrWhiteSpace(file.Tag.Title)) title = file.Tag.Title;
                    artist = file.Tag.Performers?.FirstOrDefault() ?? "";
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
                items.Add(new { fileKey = path, path = relative, title, artist, cover, duration, tagReadOk });
            }
        }
        catch (Exception ex)
        {
            scanComplete = false;
            errors.Add("Ошибка обхода папки: " + ex.Message);
            await LogAsync("ENUMERATION ERROR: " + ex);
        }
        await LogAsync($"SCAN COMPLETE: candidates={candidates}, indexed={items.Count}, errors={errors.Count}, complete={scanComplete}, folder={musicRoot}");
        PostMessage(new { type = "folder-index", root = musicRoot, items, scanErrors = errors, candidates, scanComplete });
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
        if (Browser.CoreWebView2 is null) return;
        if (miniMode) { await ExitMiniModeAsync(); return; }
        string playing = await Browser.CoreWebView2.ExecuteScriptAsync(
            "String(!!document.getElementById('mini') && !document.getElementById('mini').hidden)");
        if (!string.Equals(playing, "\"true\"", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Сначала запусти трек — мини-плееру нужно что-то показывать.",
                "X-player", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        normalWidth = Width;
        normalHeight = Height;
        miniMode = true;
        await ApplyMiniPresentationAsync();
        Width = 470; Height = 176; MinWidth = 470; MaxWidth = 470;
        MinHeight = 176; MaxHeight = 176;
        ResizeMode = ResizeMode.NoResize; Topmost = true;
        FolderButton.Visibility = Visibility.Collapsed;
        MiniButton.Content = "ВЕРНУТЬ ПЛЕЕР";
    }

    private async Task ExitMiniModeAsync()
    {
        if (!miniMode) return;
        miniMode = false;
        await RemoveMiniPresentationAsync();
        Topmost = false; ResizeMode = ResizeMode.CanResize;
        MinWidth = 900; MinHeight = 650;
        MaxWidth = double.PositiveInfinity; MaxHeight = double.PositiveInfinity;
        Width = normalWidth > 0 ? normalWidth : 1240;
        Height = normalHeight > 0 ? normalHeight : 800;
        FolderButton.Visibility = Visibility.Visible;
        MiniButton.Content = "МИНИ-ПЛЕЕР";
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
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