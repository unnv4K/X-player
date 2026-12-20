using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;

namespace XPlayer;

public sealed class MiniPlayerWindow : Window
{
    private readonly Action playPause, previous, next;
    private readonly Action<double> seek;
    private readonly Image cover;
    private readonly TextBlock title, artist, playButton, elapsed, duration;
    private readonly Slider progress;
    private bool dragging;

    public MiniPlayerWindow(Action playPause, Action previous, Action next, Action<double> seek)
    {
        this.playPause = playPause; this.previous = previous; this.next = next; this.seek = seek;
        Title = "X-player Mini Player";
        Width = 390; Height = 158; MinWidth = 390; MaxWidth = 390; MinHeight = 158; MaxHeight = 158;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true;
        Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var shell = new Border { Background = new SolidColorBrush(Color.FromArgb(247, 15, 19, 27)), BorderBrush = new SolidColorBrush(Color.FromArgb(105, 220, 230, 245)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(12) };
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        cover = new Image { Width = 52, Height = 52, Stretch = Stretch.UniformToFill };
        var coverBorder = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromRgb(38, 46, 60)), ClipToBounds = true, Child = cover, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(coverBorder, 0); Grid.SetColumn(coverBorder, 0); root.Children.Add(coverBorder);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) };
        title = new TextBlock { Text = "Ничего не играет", Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        artist = new TextBlock { Text = "X-player", Foreground = new SolidColorBrush(Color.FromRgb(145, 158, 178)), FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        info.Children.Add(title); info.Children.Add(artist);
        Grid.SetColumn(info, 1); root.Children.Add(info);
        var close = MakeButton("×", Hide, 28); Grid.SetColumn(close, 2); root.Children.Add(close);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(MakeButton("◀", previous, 38));
        playButton = MakeButton("▶", playPause, 42); playButton.FontSize = 17; playButton.Foreground = Brushes.White;
        controls.Children.Add(playButton); controls.Children.Add(MakeButton("▶", next, 38));
        Grid.SetRow(controls, 1); Grid.SetColumnSpan(controls, 3); root.Children.Add(controls);

        var timeline = new Grid { Margin = new Thickness(2, 3, 2, 0) };
        timeline.RowDefinitions.Add(new RowDefinition { Height = new GridLength(17) });
        timeline.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        progress = new Slider { Minimum = 0, Maximum = 1, Height = 17, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        progress.PreviewMouseLeftButtonDown += (_, _) => dragging = true;
        progress.PreviewMouseLeftButtonUp += (_, _) => { dragging = false; seek(progress.Value); };
        Grid.SetRow(progress, 0); timeline.Children.Add(progress);
        var times = new Grid(); times.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); times.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        elapsed = new TextBlock { Text = "0:00", Foreground = new SolidColorBrush(Color.FromRgb(130, 145, 166)), FontSize = 9 };
        duration = new TextBlock { Text = "0:00", Foreground = new SolidColorBrush(Color.FromRgb(130, 145, 166)), FontSize = 9, HorizontalAlignment = HorizontalAlignment.Right };
        times.Children.Add(elapsed); Grid.SetColumn(duration, 1); times.Children.Add(duration);
        Grid.SetRow(times, 1); timeline.Children.Add(times);
        Grid.SetRow(timeline, 2); Grid.SetColumnSpan(timeline, 3); root.Children.Add(timeline);

        shell.Child = root; Content = shell;
        shell.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Hide(); else if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
    }

    private static TextBlock MakeButton(string text, Action action, double width)
    {
        var t = new TextBlock { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(185, 198, 216)), FontSize = 13, Width = width, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
        t.MouseLeftButtonUp += (_, _) => action(); return t;
    }

    public void UpdateTrack(string trackTitle, string trackArtist, ImageSource? image, bool playing, double position, double total)
    {
        title.Text = trackTitle; artist.Text = trackArtist; cover.Source = image; playButton.Text = playing ? "Ⅱ" : "▶";
        progress.Maximum = Math.Max(1, total);
        if (!dragging) progress.Value = Math.Clamp(position, 0, progress.Maximum);
        elapsed.Text = TimeSpan.FromSeconds(Math.Max(0, position)).ToString(@"m\:ss");
        duration.Text = TimeSpan.FromSeconds(Math.Max(0, total)).ToString(@"m\:ss");
    }
}