using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;
using Control = System.Windows.Controls.Control;
using Orientation = System.Windows.Controls.Orientation;
using System.Windows.Input;
using Cursors = System.Windows.Input.Cursors;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace XPlayer;

internal sealed class MiniPlayerWindow : Window
{
    private readonly Action<string> command;
    private readonly Action restore;
    private readonly TextBlock titleText;
    private readonly TextBlock artistText;
    private readonly Border coverContainer;
    private string? lastCoverData;
    private readonly Button shuffleButton;
    private readonly Button playButton;
    private readonly Button repeatButton;
    private readonly Border[] bars;
    private readonly DispatcherTimer animationTimer;
    private readonly Random random = new();
    private bool isPlaying;
    private bool isShuffle;
    private int repeatMode;

    public MiniPlayerWindow(Action<string> command, Action restore)
    {
        this.command = command;
        this.restore = restore;

        Title = "X-player mini";
        Width = 448;
        Height = 88;
        MinWidth = Width;
        MaxWidth = Width;
        MinHeight = Height;
        MaxHeight = Height;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var shell = new Border
        {
            CornerRadius = new CornerRadius(28),
            BorderThickness = new Thickness(1),
            BorderBrush = new LinearGradientBrush(
                Color.FromArgb(245, 255, 255, 255),
                Color.FromArgb(175, 207, 220, 228), 90),
            Background = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromArgb(224, 232, 240, 244), 0),
                    new(Color.FromArgb(204, 172, 188, 198), .48),
                    new(Color.FromArgb(218, 111, 130, 141), 1)
                }, 90),
            Padding = new Thickness(12, 9, 10, 9),
            Effect = new DropShadowEffect
            {
                Color = Color.FromRgb(8, 13, 17),
                BlurRadius = 22,
                ShadowDepth = 5,
                Opacity = .30
            }
        };

        shell.MouseLeftButtonDown += Shell_MouseLeftButtonDown;

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var trackPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(1, 0, 8, 0)
        };

        coverContainer = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(12),
            Background = new LinearGradientBrush(
                Color.FromRgb(237, 243, 246), Color.FromRgb(147, 165, 175), 135),
            BorderBrush = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = "♫",
                FontFamily = new FontFamily("Segoe UI Symbol"),
                FontSize = 25,
                Foreground = new SolidColorBrush(Color.FromRgb(45, 58, 65)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center
            },
            Effect = new DropShadowEffect { BlurRadius = 7, ShadowDepth = 2, Opacity = .16 }
        };
        trackPanel.Children.Add(coverContainer);

        var textPanel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            Width = 146
        };
        titleText = new TextBlock
        {
            Text = "X-player",
            Foreground = new SolidColorBrush(Color.FromRgb(31, 41, 47)),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        artistText = new TextBlock
        {
            Text = "Музыка",
            Foreground = new SolidColorBrush(Color.FromRgb(74, 88, 96)),
            FontSize = 10,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 2, 0, 2)
        };
        var visualizer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Height = 10,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        bars = new Border[5];
        for (int i = 0; i < bars.Length; i++)
        {
            bars[i] = new Border
            {
                Width = 3,
                Height = 2,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Color.FromRgb(67, 83, 91)),
                Margin = new Thickness(0, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            visualizer.Children.Add(bars[i]);
        }
        textPanel.Children.Add(titleText);
        textPanel.Children.Add(artistText);
        textPanel.Children.Add(visualizer);
        trackPanel.Children.Add(textPanel);
        root.Children.Add(trackPanel);

        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        shuffleButton = CreateButton("🔀", "shuffle", 31);
        var previousButton = CreateButton("⏮", "previous", 31);
        playButton = CreateButton("▶", "play", 36, true);
        var nextButton = CreateButton("⏭", "next", 31);
        repeatButton = CreateButton("↻", "repeat", 31);
        var restoreButton = CreateButton("↗", "restore", 27);

        controls.Children.Add(shuffleButton);
        controls.Children.Add(previousButton);
        controls.Children.Add(playButton);
        controls.Children.Add(nextButton);
        controls.Children.Add(repeatButton);
        controls.Children.Add(restoreButton);
        Grid.SetColumn(controls, 1);
        root.Children.Add(controls);

        shell.Child = root;
        Content = shell;

        animationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(125) };
        animationTimer.Tick += (_, _) => AnimateBars();
        animationTimer.Start();
        Closed += (_, _) => animationTimer.Stop();
    }

    private Button CreateButton(string glyph, string action, double size, bool primary = false)
    {
        var button = new Button
        {
            Width = size,
            Height = size,
            Margin = new Thickness(2, 0, 2, 0),
            Padding = new Thickness(0),
            Content = glyph,
            FontFamily = new FontFamily("Segoe UI Symbol"),
            FontSize = primary ? 17 : 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(primary ? Color.FromRgb(246, 249, 250) : Color.FromRgb(42, 54, 61)),
            Background = primary
                ? new LinearGradientBrush(Color.FromRgb(75, 91, 100), Color.FromRgb(35, 46, 52), 135)
                : new LinearGradientBrush(Color.FromArgb(224, 255, 255, 255), Color.FromArgb(155, 190, 204, 212), 135),
            BorderBrush = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Focusable = false,
            ToolTip = action switch
            {
                "shuffle" => "Перемешивание",
                "previous" => "Предыдущий трек",
                "play" => "Пауза / воспроизведение",
                "next" => "Следующий трек",
                "repeat" => "Режим повтора",
                _ => "Вернуть полный плеер"
            }
        };
        var template = new ControlTemplate(typeof(Button));
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(size / 2));
        frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        frame.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(presenter);
        template.VisualTree = frame;
        button.Template = template;
        button.Click += (_, _) =>
        {
            if (action == "restore") restore();
            else command(action);
        };
        return button;
    }

    private void Shell_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        DependencyObject? current = e.OriginalSource as DependencyObject;
        while (current is not null)
        {
            if (current is Button) return;
            current = VisualTreeHelper.GetParent(current);
        }
        try { DragMove(); } catch { }
    }

    public void UpdateState(string title, string artist, bool playing, bool shuffle, int repeat, string? coverData = null)
    {
        UpdateCover(coverData);
        titleText.Text = string.IsNullOrWhiteSpace(title) ? "X-player" : title;
        artistText.Text = string.IsNullOrWhiteSpace(artist) ? "Неизвестный исполнитель" : artist;
        isPlaying = playing;
        isShuffle = shuffle;
        repeatMode = Math.Clamp(repeat, 0, 2);
        playButton.Content = isPlaying ? "Ⅱ" : "▶";
        shuffleButton.Background = isShuffle
            ? new LinearGradientBrush(Color.FromRgb(255, 255, 255), Color.FromRgb(193, 210, 218), 135)
            : new LinearGradientBrush(Color.FromArgb(224, 255, 255, 255), Color.FromArgb(155, 190, 204, 212), 135);
        shuffleButton.BorderBrush = new SolidColorBrush(Color.FromArgb(isShuffle ? (byte)255 : (byte)210, 255, 255, 255));
        repeatButton.Content = repeatMode == 2 ? "↻¹" : "↻";
        repeatButton.Background = repeatMode > 0
            ? new LinearGradientBrush(Color.FromRgb(255, 255, 255), Color.FromRgb(193, 210, 218), 135)
            : new LinearGradientBrush(Color.FromArgb(224, 255, 255, 255), Color.FromArgb(155, 190, 204, 212), 135);
    }

    private void UpdateCover(string? data)
    {
        if (string.Equals(data, lastCoverData, StringComparison.Ordinal)) return;
        lastCoverData = data;
        try
        {
            if (string.IsNullOrWhiteSpace(data) || !data.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                coverContainer.Child = CreateCoverPlaceholder();
                return;
            }
            int comma = data.IndexOf(',');
            if (comma < 0) throw new FormatException("Invalid cover data URI.");
            byte[] bytes = Convert.FromBase64String(data[(comma + 1)..]);
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.DecodePixelWidth = 96;
            bitmap.EndInit();
            bitmap.Freeze();
            coverContainer.Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill };
        }
        catch
        {
            coverContainer.Child = CreateCoverPlaceholder();
            lastCoverData = null;
        }
    }

    private static TextBlock CreateCoverPlaceholder() => new()
    {
        Text = "♫",
        FontFamily = new FontFamily("Segoe UI Symbol"),
        FontSize = 25,
        Foreground = new SolidColorBrush(Color.FromRgb(45, 58, 65)),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center
    };

    private void AnimateBars()
    {
        foreach (var bar in bars)
            bar.Height = isPlaying ? random.Next(3, 11) : 2;
    }
}
