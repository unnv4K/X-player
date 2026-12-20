using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Input;

namespace XPlayer;

public partial class MainWindow : Window
{
    private const string VirtualHost = "xplayer.local";
    private readonly string appDataRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X-player");
    private bool miniMode;
    private double normalWidth;
    private double normalHeight;

    public MainWindow()
    {
        InitializeComponent();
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
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost, assetsFolder, CoreWebView2HostResourceAccessKind.Allow);

            Browser.Source = new Uri($"https://{VirtualHost}/index.html");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Не удалось запустить встроенный браузер X-player.\n\n" +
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
              "#app { max-width:620px !important; padding:18px !important; }",
              "#list, #list2 { overscroll-behavior:contain; }"
            ].join("\\n");
            document.head.appendChild(style);
          }
          document.title = 'X-player';
          const brand = document.querySelector('.top h1');
          if (brand) brand.textContent = 'X-player';
          const welcome = document.querySelectorAll('#wel p');
          if (welcome[0]) welcome[0].textContent = 'Добавляй аудиофайлы с компьютера и собирай свою библиотеку.';
          if (welcome[1]) welcome[1].textContent = 'Оригинальный Rainy-player: плейлисты, очередь, эквалайзер, визуализатор и тексты песен.';
          if (welcome[2]) welcome[2].textContent = 'Музыка и настройки сохраняются на этом компьютере.';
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
        const string script = """
        (() => document.getElementById('xplayer-mini-style')?.remove())();
        """;
        if (Browser.CoreWebView2 is not null)
            await Browser.CoreWebView2.ExecuteScriptAsync(script);
    }

    private void Core_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.TryGetWebMessageAsString() == "restore")
            _ = ExitMiniModeAsync();
    }

    private async void Mini_Click(object sender, RoutedEventArgs e)
    {
        if (Browser.CoreWebView2 is null) return;

        if (miniMode)
        {
            await ExitMiniModeAsync();
            return;
        }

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

        Width = 470;
        Height = 176;
        MinWidth = 470;
        MaxWidth = 470;
        MinHeight = 176;
        MaxHeight = 176;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        MiniButton.Content = "ВЕРНУТЬ ПЛЕЕР";
    }

    private async Task ExitMiniModeAsync()
    {
        if (!miniMode) return;
        miniMode = false;
        await RemoveMiniPresentationAsync();

        Topmost = false;
        ResizeMode = ResizeMode.CanResize;
        MinWidth = 900;
        MinHeight = 650;
        Width = normalWidth > 0 ? normalWidth : 1080;
        Height = normalHeight > 0 ? normalHeight : 800;
        MiniButton.Content = "МИНИ-ПЛЕЕР";
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Browser.CoreWebView2 is null) return;
        string? selector = e.Key switch
        {
            Key.MediaPlayPause => "#pp",
            Key.MediaNextTrack => "#next",
            Key.MediaPreviousTrack => "#prev",
            _ => null
        };
        if (selector is null) return;

        e.Handled = true;
        await Browser.CoreWebView2.ExecuteScriptAsync(
            $"document.querySelector('{selector}')?.click()");
    }
}
