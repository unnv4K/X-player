using Microsoft.Win32;
using NAudio.Wave;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace XPlayer;

public partial class MainWindow : Window
{
    private const string AllTracks = "Все треки";
    private readonly ObservableCollection<Track> tracks = new();
    private readonly ObservableCollection<string> playlists = new() { AllTracks };
    private readonly Dictionary<string, List<string>> playlistPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> favoritePaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> historyPaths = new();
    private readonly ObservableCollection<Track> playbackQueue = new();
    private QueueWindow? queueWindow;
    private string libraryFilter = "all";
    private DateTime? sleepDeadline;
    private int sleepTimerIndex;
    private readonly List<Rectangle> visualizerBars = new();
    private readonly List<(TimeSpan Time, string Text)> currentLyrics = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Random random = new();
    private readonly string libraryFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "X-player", "library.json");
    private readonly string legacyLibraryFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlassMusic", "library.json");
    private ICollectionView? trackView;
    private AudioFileReader? reader;
    private WaveOutEvent? output;
    private EqualizerSampleProvider? equalizer;
    private int currentIndex = -1;
    private int selectedOutputDevice = -1;
    private string currentPlaylist = AllTracks;
    private bool changingSeek;
    private bool initializing = true;
    private bool settingPreset;
    private bool eqEnabled = true;
    private bool shuffle;
    private RepeatMode repeatMode = RepeatMode.Off;
    private bool closing;
    private MiniPlayerWindow? miniPlayer;

    public MainWindow()
    {
        InitializeComponent();
        trackView = CollectionViewSource.GetDefaultView(tracks);
        trackView.Filter = FilterTrack;
        TrackList.ItemsSource = trackView;
        PlaylistCombo.ItemsSource = playlists;
        timer.Tick += Timer_Tick;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        LoadLibrary();
        InitializeVisualizer();
        PopulateOutputDevices();
        PlaylistCombo.SelectedItem = AllTracks;
        initializing = false;
        ApplyEqualizer();
        UpdateTrackCount();
        RestorePreferences();
        timer.Start();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        closing = true;
        timer.Stop();
        SaveLibrary();
        miniPlayer?.Close();
        miniPlayer = null;
        queueWindow?.Close();
        queueWindow = null;
        StopPlayback();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void PopulateOutputDevices()
    {
        OutputDeviceCombo.Items.Clear();
        OutputDeviceCombo.Items.Add(new AudioOutputChoice("Системное устройство", -1));
        for (int i = 0; i < WaveOut.DeviceCount; i++)
        {
            try
            {
                var caps = WaveOut.GetCapabilities(i);
                OutputDeviceCombo.Items.Add(new AudioOutputChoice(caps.ProductName, i));
            }
            catch { }
        }
        OutputDeviceCombo.SelectedIndex = 0;
    }

    private void AddTracks_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Добавить музыку",
            Filter = "Аудиофайлы|*.mp3;*.wav;*.aiff;*.aif;*.wma;*.m4a;*.mp4|Все файлы|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;

        int added = 0;
        foreach (string file in dialog.FileNames)
        {
            Track? track = tracks.FirstOrDefault(t => string.Equals(t.Path, file, StringComparison.OrdinalIgnoreCase));
            if (track is null)
            {
                track = ReadMetadata(file);
                tracks.Add(track);
                added++;
            }

            if (!string.Equals(currentPlaylist, AllTracks, StringComparison.OrdinalIgnoreCase))
            {
                if (!playlistPaths.TryGetValue(currentPlaylist, out var paths))
                    playlistPaths[currentPlaylist] = paths = new List<string>();
                if (!paths.Contains(file, StringComparer.OrdinalIgnoreCase))
                    paths.Add(file);
            }
        }

        RefreshLibrary();
        SaveLibrary();
        if (added > 0 && currentIndex < 0 && trackView?.Cast<Track>().FirstOrDefault() is Track first)
            TrackList.SelectedItem = first;
    }

    private static Track ReadMetadata(string path)
    {
        var track = new Track
        {
            Path = path,
            Title = Path.GetFileNameWithoutExtension(path)
        };
        try
        {
            using var tag = TagLib.File.Create(path);
            if (!string.IsNullOrWhiteSpace(tag.Tag.Title)) track.Title = tag.Tag.Title;
            if (!string.IsNullOrWhiteSpace(tag.Tag.FirstPerformer)) track.Artist = tag.Tag.FirstPerformer;
            if (!string.IsNullOrWhiteSpace(tag.Tag.Album)) track.Album = tag.Tag.Album;
            track.Duration = tag.Properties.Duration.ToString(@"m\:ss");
        }
        catch { }
        return track;
    }

    private bool FilterTrack(object item)
    {
        if (item is not Track track) return false;
        string query = SearchBox?.Text.Trim() ?? "";
        bool matchesSearch = string.IsNullOrWhiteSpace(query) ||
            track.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            track.Artist.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            track.Album.Contains(query, StringComparison.OrdinalIgnoreCase);
        bool matchesPlaylist = libraryFilter switch
        {
            "favorites" => favoritePaths.Contains(track.Path),
            "history" => historyPaths.Contains(track.Path),
            _ => string.Equals(currentPlaylist, AllTracks, StringComparison.OrdinalIgnoreCase) ||
                 (playlistPaths.TryGetValue(currentPlaylist, out var paths) &&
                  paths.Contains(track.Path, StringComparer.OrdinalIgnoreCase))
        };
        return matchesSearch && matchesPlaylist;
    }

    private void TrackList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TrackList.SelectedItem is not Track track) return;
        int index = tracks.IndexOf(track);
        if (index >= 0 && index != currentIndex)
            PlayTrack(index);
    }

    private void PlaylistCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PlaylistCombo.SelectedItem is not string name) return;
        currentPlaylist = name;
        libraryFilter = "all";
        RefreshLibrary();
    }

    private void CreatePlaylist_Click(object sender, RoutedEventArgs e)
    {
        string name = NewPlaylistBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        if (string.Equals(name, AllTracks, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Это название зарезервировано.", "X-player", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!playlists.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            playlists.Add(name);
            playlistPaths[name] = new List<string>();
        }
        NewPlaylistBox.Clear();
        PlaylistCombo.SelectedItem = playlists.First(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));
        SaveLibrary();
    }

    private void RemoveTrack_Click(object sender, RoutedEventArgs e)
    {
        if (TrackList.SelectedItem is not Track track) return;
        if (string.Equals(currentPlaylist, AllTracks, StringComparison.OrdinalIgnoreCase))
        {
            if (currentIndex == tracks.IndexOf(track)) StopPlayback();
            tracks.Remove(track);
            foreach (var list in playlistPaths.Values)
                list.RemoveAll(p => string.Equals(p, track.Path, StringComparison.OrdinalIgnoreCase));
        }
        else if (playlistPaths.TryGetValue(currentPlaylist, out var paths))
        {
            paths.RemoveAll(p => string.Equals(p, track.Path, StringComparison.OrdinalIgnoreCase));
            if (currentIndex == tracks.IndexOf(track)) StopPlayback();
        }
        TrackList.SelectedItem = null;
        RefreshLibrary();
        SaveLibrary();
    }

    private void RefreshLibrary()
    {
        trackView?.Refresh();
        UpdateTrackCount();
    }

    private void UpdateTrackCount()
    {
        if (TrackCountText is null) return;
        int visible = trackView?.Cast<object>().Count() ?? 0;
        TrackCountText.Text = $"{visible} / {tracks.Count} треков";
    }

    private void PlayTrack(int index)
    {
        if (index < 0 || index >= tracks.Count) return;
        StopPlayback();
        currentIndex = index;
        Track track = tracks[index];
        historyPaths.RemoveAll(p => string.Equals(p, track.Path, StringComparison.OrdinalIgnoreCase));
        historyPaths.Insert(0, track.Path);
        if (historyPaths.Count > 500) historyPaths.RemoveAt(historyPaths.Count - 1);
        SaveLibrary();
        try
        {
            reader = new AudioFileReader(track.Path) { Volume = (float)(VolumeSlider.Value / 100.0) };
            equalizer = new EqualizerSampleProvider(reader);
            ApplyEqualizer();
            output = new WaveOutEvent
            {
                DeviceNumber = selectedOutputDevice,
                DesiredLatency = 100,
                NumberOfBuffers = 3
            };
            output.Init(equalizer);
            output.Play();

            if (!trackView!.Contains(track))
            {
                currentPlaylist = AllTracks;
                PlaylistCombo.SelectedItem = AllTracks;
                trackView.Refresh();
            }
            TrackList.SelectedItem = track;
            NowTitle.Text = track.Title;
            NowArtist.Text = track.Artist;
            AlbumText.Text = string.IsNullOrWhiteSpace(track.Album) ? "X-PLAYER" : track.Album.ToUpperInvariant();
            FavoriteButton.Content = favoritePaths.Contains(track.Path) ? "★ В ИЗБРАННОМ" : "☆ В ИЗБРАННОЕ";
            DurationText.Text = reader.TotalTime.ToString(@"m\:ss");
            CurrentTimeText.Text = "0:00";
            PlaybackStatus.Text = "PLAYING";
            PlayButton.Content = "Ⅱ";
            SeekSlider.Value = 0;
            LoadCover(track.Path);
            LoadLyrics(track.Path);
            SyncMiniPlayer();
        }
        catch (Exception ex)
        {
            StopPlayback();
            PlaybackStatus.Text = "ERROR";
            MessageBox.Show(this,
                $"Не удалось открыть файл:\n{track.Path}\n\n{ex.Message}",
                "X-player", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void LoadCover(string path)
    {
        CoverImage.Source = null;
        CoverFallback.Visibility = Visibility.Visible;
        try
        {
            using var file = TagLib.File.Create(path);
            var picture = file.Tag.Pictures.FirstOrDefault();
            if (picture is null) return;
            using var stream = new MemoryStream(picture.Data.Data);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            CoverImage.Source = bitmap;
            CoverFallback.Visibility = Visibility.Collapsed;
        }
        catch { }
    }

    private void StopPlayback()
    {
        try { output?.Stop(); } catch { }
        output?.Dispose();
        output = null;
        reader?.Dispose();
        reader = null;
        equalizer = null;
        if (!closing && PlayButton is not null)
            PlayButton.Content = "▶";
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (output is null)
        {
            if (currentIndex >= 0) PlayTrack(currentIndex);
            else if (trackView?.Cast<Track>().FirstOrDefault() is Track first) PlayTrack(tracks.IndexOf(first));
            return;
        }

        if (output.PlaybackState == PlaybackState.Playing)
        {
            output.Pause();
            PlaybackStatus.Text = "PAUSED";
            PlayButton.Content = "▶";
        }
        else
        {
            output.Play();
            PlaybackStatus.Text = "PLAYING";
            PlayButton.Content = "Ⅱ";
        }
        SyncMiniPlayer();
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (tracks.Count == 0) return;
        if (reader is not null && reader.CurrentTime.TotalSeconds > 3)
        {
            reader.CurrentTime = TimeSpan.Zero;
            return;
        }
        AdvanceTrack(true, previous: true);
    }

    private void Next_Click(object sender, RoutedEventArgs e) => AdvanceTrack(true);

    private void AdvanceTrack(bool manual, bool previous = false)
    {
        if (!previous && playbackQueue.Count > 0)
        {
            Track queued = playbackQueue[0];
            playbackQueue.RemoveAt(0);
            UpdateQueueButton();
            int queuedIndex = tracks.IndexOf(queued);
            if (queuedIndex >= 0) { PlayTrack(queuedIndex); return; }
        }
        var queue = trackView?.Cast<Track>().ToList() ?? new List<Track>();
        if (queue.Count == 0) return;

        if (repeatMode == RepeatMode.One && !previous && !manual && currentIndex >= 0)
        {
            PlayTrack(currentIndex);
            return;
        }

        int position = queue.FindIndex(t => tracks.IndexOf(t) == currentIndex);
        int nextPosition;
        if (shuffle && queue.Count > 1 && !previous)
        {
            do { nextPosition = random.Next(queue.Count); }
            while (nextPosition == position);
        }
        else
        {
            nextPosition = position + (previous ? -1 : 1);
            if (nextPosition < 0) nextPosition = queue.Count - 1;
            if (nextPosition >= queue.Count)
            {
                if (!manual && repeatMode == RepeatMode.Off)
                {
                    StopPlayback();
                    PlaybackStatus.Text = "FINISHED";
                    return;
                }
                nextPosition = 0;
            }
        }
        PlayTrack(tracks.IndexOf(queue[nextPosition]));
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (sleepDeadline is DateTime deadline && DateTime.Now >= deadline)
        {
            sleepDeadline = null;
            if (output?.PlaybackState == PlaybackState.Playing)
            {
                output.Pause();
                PlaybackStatus.Text = "SLEEP TIMER";
                PlayButton.Content = "▶";
            }
            SleepTimerButton.Content = "Таймер сна: выкл.";
            SyncMiniPlayer();
        }
        if (reader is null) { UpdateVisualizer(); return; }
        UpdateVisualizer();
        UpdateLyrics();
        if (output?.PlaybackState == PlaybackState.Stopped && reader.Position >= reader.Length - 1)
        {
            AdvanceTrack(false);
            return;
        }
        changingSeek = true;
        SeekSlider.Maximum = Math.Max(1, reader.TotalTime.TotalSeconds);
        SeekSlider.Value = Math.Clamp(reader.CurrentTime.TotalSeconds, 0, SeekSlider.Maximum);
        CurrentTimeText.Text = reader.CurrentTime.ToString(@"m\:ss");
        changingSeek = false;
        SyncMiniPlayer();
    }

    private void InitializeVisualizer()
    {
        if (VisualizerCanvas is null) return;
        VisualizerCanvas.Children.Clear();
        visualizerBars.Clear();
        const int count = 24;
        const double barWidth = 6;
        const double gap = 5;
        for (int i = 0; i < count; i++)
        {
            var bar = new Rectangle
            {
                Width = barWidth,
                Height = 3,
                RadiusX = 2,
                RadiusY = 2,
                Fill = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(190, 204, 224)),
                Opacity = 0.78
            };
            Canvas.SetLeft(bar, i * (barWidth + gap));
            VisualizerCanvas.Children.Add(bar);
            visualizerBars.Add(bar);
        }
    }

    private void UpdateVisualizer()
    {
        if (visualizerBars.Count == 0) return;
        float[] levels = equalizer?.GetVisualizerLevels() ?? Array.Empty<float>();
        bool active = output?.PlaybackState == PlaybackState.Playing;
        for (int i = 0; i < visualizerBars.Count; i++)
        {
            double level = active && i < levels.Length ? levels[i] : 0;
            double height = Math.Clamp(3 + level * 38, 3, 41);
            visualizerBars[i].Height = height;
            Canvas.SetTop(visualizerBars[i], Math.Max(0, 42 - height));
        }
    }

    private void LoadLyrics(string audioPath)
    {
        currentLyrics.Clear();
        LyricsText.Text = "Рядом с треком нет файла .lrc";
        string path = Path.ChangeExtension(audioPath, ".lrc");
        if (!File.Exists(path)) return;
        try
        {
            var pattern = new Regex(@"\[(\d{2}):(\d{2})(?:\.(\d{1,3}))?\](.*)");
            foreach (string line in File.ReadLines(path))
            {
                Match match = pattern.Match(line);
                if (!match.Success) continue;
                int minutes = int.Parse(match.Groups[1].Value);
                int seconds = int.Parse(match.Groups[2].Value);
                string fraction = match.Groups[3].Value;
                int milliseconds = fraction.Length switch
                {
                    1 => int.Parse(fraction) * 100,
                    2 => int.Parse(fraction) * 10,
                    3 => int.Parse(fraction),
                    _ => 0
                };
                string text = match.Groups[4].Value.Trim();
                if (text.Length > 0)
                    currentLyrics.Add((TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds) +
                        TimeSpan.FromMilliseconds(milliseconds), text));
            }
            currentLyrics.Sort((a, b) => a.Time.CompareTo(b.Time));
            if (currentLyrics.Count > 0) LyricsText.Text = currentLyrics[0].Text;
        }
        catch (Exception ex) { Debug.WriteLine($"LRC load failed: {ex}"); }
    }

    private void UpdateLyrics()
    {
        if (currentLyrics.Count == 0 || reader is null) return;
        TimeSpan position = reader.CurrentTime;
        int index = currentLyrics.FindLastIndex(line => line.Time <= position);
        if (index >= 0) LyricsText.Text = currentLyrics[index].Text;
    }

    private void SeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (reader is null || changingSeek) return;
        reader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(SeekSlider.Value, 0, reader.TotalTime.TotalSeconds));
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (reader is not null) reader.Volume = (float)(e.NewValue / 100.0);
        if (VolumeText is not null) VolumeText.Text = $"{(int)e.NewValue}%";
    }

    private void EqSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (settingPreset) return;
        if (EqPresetCombo is not null && EqPresetCombo.SelectedIndex != 5)
            EqPresetCombo.SelectedIndex = 5;
        ApplyEqualizer();
    }

    private void ApplyEqualizer()
    {
        if (equalizer is null || Eq80 is null) return;
        equalizer.Enabled = eqEnabled;
        equalizer.SetGain(0, (float)Eq80.Value);
        equalizer.SetGain(1, (float)Eq250.Value);
        equalizer.SetGain(2, (float)Eq1k.Value);
        equalizer.SetGain(3, (float)Eq4k.Value);
        equalizer.SetGain(4, (float)Eq12k.Value);
    }

    private void EqToggle_Click(object sender, RoutedEventArgs e)
    {
        eqEnabled = !eqEnabled;
        EqToggleButton.Content = eqEnabled ? "EQ ON" : "EQ OFF";
        EqToggleButton.Opacity = eqEnabled ? 1.0 : 0.55;
        ApplyEqualizer();
        SaveLibrary();
    }

    private void EqPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || settingPreset || EqPresetCombo.SelectedIndex < 0) return;
        float[]? values = EqPresetCombo.SelectedIndex switch
        {
            0 => [0, 0, 0, 0, 0],
            1 => [6, 4, 0, -1, -2],
            2 => [-2, 0, 4, 3, 1],
            3 => [-2, -1, 0, 4, 6],
            4 => [4, 2, -1, 3, 4],
            _ => null
        };
        if (values is null) return;
        settingPreset = true;
        Eq80.Value = values[0]; Eq250.Value = values[1]; Eq1k.Value = values[2];
        Eq4k.Value = values[3]; Eq12k.Value = values[4];
        settingPreset = false;
        ApplyEqualizer();
        SaveLibrary();
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        shuffle = !shuffle;
        ShuffleButton.Opacity = shuffle ? 1.0 : 0.55;
        ShuffleButton.Content = shuffle ? "SHUFFLE ON" : "SHUFFLE";
        SaveLibrary();
    }

    private void Repeat_Click(object sender, RoutedEventArgs e)
    {
        repeatMode = repeatMode switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off
        };
        RepeatButton.Content = repeatMode switch
        {
            RepeatMode.All => "REPEAT ALL",
            RepeatMode.One => "REPEAT ONE",
            _ => "REPEAT OFF"
        };
        RepeatButton.Opacity = repeatMode == RepeatMode.Off ? 0.55 : 1.0;
        SaveLibrary();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshLibrary();

    private void QueueSelected_Click(object sender, RoutedEventArgs e)
    {
        if (TrackList.SelectedItem is not Track track) return;
        playbackQueue.Add(track);
        UpdateQueueButton();
        SaveLibrary();
    }

    private void Queue_Click(object sender, RoutedEventArgs e)
    {
        if (queueWindow is null)
        {
            queueWindow = new QueueWindow(playbackQueue, () => { UpdateQueueButton(); SaveLibrary(); });
            queueWindow.Closed += (_, _) => queueWindow = null;
            queueWindow.Show();
        }
        else { queueWindow.Show(); queueWindow.Activate(); }
    }

    private void UpdateQueueButton()
    {
        if (QueueButton is not null) QueueButton.Content = $"QUEUE {playbackQueue.Count}";
    }

    private void ShowAll_Click(object sender, RoutedEventArgs e)
    {
        libraryFilter = "all";
        RefreshLibrary();
    }

    private void ShowFavorites_Click(object sender, RoutedEventArgs e)
    {
        libraryFilter = "favorites";
        RefreshLibrary();
    }

    private void ShowHistory_Click(object sender, RoutedEventArgs e)
    {
        libraryFilter = "history";
        RefreshLibrary();
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (currentIndex < 0 || currentIndex >= tracks.Count) return;
        string path = tracks[currentIndex].Path;
        if (!favoritePaths.Add(path)) favoritePaths.Remove(path);
        FavoriteButton.Content = favoritePaths.Contains(path) ? "★ В ИЗБРАННОМ" : "☆ В ИЗБРАННОЕ";
        RefreshLibrary();
        SaveLibrary();
    }

    private void SleepTimer_Click(object sender, RoutedEventArgs e)
    {
        int[] options = [0, 15, 30, 45, 60];
        sleepTimerIndex = (sleepTimerIndex + 1) % options.Length;
        int minutes = options[sleepTimerIndex];
        sleepDeadline = minutes == 0 ? null : DateTime.Now.AddMinutes(minutes);
        SleepTimerButton.Content = minutes == 0 ? "Таймер сна: выкл." : $"Таймер сна: {minutes} мин";
    }

    private void OutputDeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || OutputDeviceCombo.SelectedItem is not AudioOutputChoice choice) return;
        selectedOutputDevice = choice.DeviceNumber;
        if (reader is null || currentIndex < 0) return;

        TimeSpan position = reader.CurrentTime;
        bool wasPlaying = output?.PlaybackState == PlaybackState.Playing;
        int index = currentIndex;
        PlayTrack(index);
        if (reader is not null)
        {
            reader.CurrentTime = TimeSpan.FromSeconds(Math.Min(position.TotalSeconds, reader.TotalTime.TotalSeconds));
            if (!wasPlaying)
            {
                output?.Pause();
                PlaybackStatus.Text = "PAUSED";
                PlayButton.Content = "▶";
            }
        }
        SaveLibrary();
    }

    private void RestorePreferences()
    {
        try
        {
            if (!File.Exists(libraryFile)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(libraryFile));
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("Settings", out var settings)) return;

            if (settings.TryGetProperty("Volume", out var volume)) VolumeSlider.Value = Math.Clamp(volume.GetDouble(), 0, 100);
            if (settings.TryGetProperty("EqEnabled", out var enabled)) eqEnabled = enabled.GetBoolean();
            if (settings.TryGetProperty("Eq", out var eq) && eq.ValueKind == JsonValueKind.Array && eq.GetArrayLength() == 5)
            {
                settingPreset = true;
                Eq80.Value = eq[0].GetDouble(); Eq250.Value = eq[1].GetDouble(); Eq1k.Value = eq[2].GetDouble();
                Eq4k.Value = eq[3].GetDouble(); Eq12k.Value = eq[4].GetDouble();
                settingPreset = false;
                EqPresetCombo.SelectedIndex = 5;
            }
            if (settings.TryGetProperty("Shuffle", out var sh)) shuffle = sh.GetBoolean();
            if (settings.TryGetProperty("Repeat", out var rp) && Enum.TryParse(rp.GetString(), out RepeatMode parsed)) repeatMode = parsed;
            if (settings.TryGetProperty("OutputDevice", out var od))
            {
                selectedOutputDevice = od.GetInt32();
                for (int i = 0; i < OutputDeviceCombo.Items.Count; i++)
                    if (OutputDeviceCombo.Items[i] is AudioOutputChoice item && item.DeviceNumber == selectedOutputDevice)
                        OutputDeviceCombo.SelectedIndex = i;
            }
            EqToggleButton.Content = eqEnabled ? "EQ ON" : "EQ OFF";
            EqToggleButton.Opacity = eqEnabled ? 1.0 : 0.55;
            ShuffleButton.Content = shuffle ? "SHUFFLE ON" : "SHUFFLE";
            ShuffleButton.Opacity = shuffle ? 1.0 : 0.55;
            RepeatButton.Content = repeatMode switch
            {
                RepeatMode.All => "REPEAT ALL",
                RepeatMode.One => "REPEAT ONE",
                _ => "REPEAT OFF"
            };
            RepeatButton.Opacity = repeatMode == RepeatMode.Off ? 0.55 : 1.0;
            ApplyEqualizer();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Preferences restore failed: {ex}");
        }
    }

    private void LoadLibrary()
    {
        try
        {
            if (!File.Exists(libraryFile) && File.Exists(legacyLibraryFile))
                File.Copy(legacyLibraryFile, libraryFile, overwrite: false);
            if (!File.Exists(libraryFile)) return;
            string json = File.ReadAllText(libraryFile);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (string? path in JsonSerializer.Deserialize<List<string>>(json) ?? new())
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) tracks.Add(ReadMetadata(path));
                return;
            }

            var state = JsonSerializer.Deserialize<LibraryState>(json);
            if (state is null) return;
            foreach (string path in state.Favorites.Where(File.Exists)) favoritePaths.Add(path);
            foreach (string path in state.History.Where(File.Exists).Take(500)) historyPaths.Add(path);
            foreach (string path in state.Tracks.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
                tracks.Add(ReadMetadata(path));
            foreach (var entry in state.Playlists)
            {
                if (string.Equals(entry.Key, AllTracks, StringComparison.OrdinalIgnoreCase)) continue;
                playlists.Add(entry.Key);
                playlistPaths[entry.Key] = entry.Value.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            foreach (string path in state.Queue)
            {
                Track? queued = tracks.FirstOrDefault(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase));
                if (queued is not null) playbackQueue.Add(queued);
            }
            UpdateQueueButton();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Library load failed: {ex}");
        }
    }

    private void SaveLibrary()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(libraryFile)!);
            var state = new LibraryState
            {
                Tracks = tracks.Select(t => t.Path).ToList(),
                Playlists = playlistPaths,
                Favorites = favoritePaths.ToList(),
                History = historyPaths.ToList(),
                Queue = playbackQueue.Select(t => t.Path).ToList(),
                Settings = new PlayerPreferences
                {
                    Volume = VolumeSlider?.Value ?? 80,
                    EqEnabled = eqEnabled,
                    Eq = Eq80 is null ? [0, 0, 0, 0, 0] :
                        [(float)Eq80.Value, (float)Eq250.Value, (float)Eq1k.Value, (float)Eq4k.Value, (float)Eq12k.Value],
                    Shuffle = shuffle,
                    Repeat = repeatMode.ToString(),
                    OutputDevice = selectedOutputDevice
                }
            };
            File.WriteAllText(libraryFile, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Library save failed: {ex}");
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.O)
        {
            AddTracks_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Space:
            case Key.MediaPlayPause:
                PlayPause_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.MediaNextTrack:
                AdvanceTrack(true);
                e.Handled = true;
                break;
            case Key.MediaPreviousTrack:
                Previous_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.Right:
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) AdvanceTrack(true);
                else if (reader is not null) reader.CurrentTime = TimeSpan.FromSeconds(Math.Min(reader.TotalTime.TotalSeconds, reader.CurrentTime.TotalSeconds + 5));
                e.Handled = true;
                break;
            case Key.Left:
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) Previous_Click(this, new RoutedEventArgs());
                else if (reader is not null) reader.CurrentTime = TimeSpan.FromSeconds(Math.Max(0, reader.CurrentTime.TotalSeconds - 5));
                e.Handled = true;
                break;
        }
    }

    private void Bluetooth_Click(object sender, RoutedEventArgs e) => OpenSettings("ms-settings:bluetooth");
    private void SoundSettings_Click(object sender, RoutedEventArgs e) => OpenSettings("ms-settings:sound");

    private static void OpenSettings(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch { }
    }

    private void MiniPlayer_Click(object sender, RoutedEventArgs e)
    {
        if (miniPlayer is null || !miniPlayer.IsLoaded)
        {
            miniPlayer = new MiniPlayerWindow(
                () => PlayPause_Click(this, new RoutedEventArgs()),
                () => Previous_Click(this, new RoutedEventArgs()),
                () => Next_Click(this, new RoutedEventArgs()),
                seconds => { if (reader is not null) reader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, reader.TotalTime.TotalSeconds)); });
            miniPlayer.Closed += (_, _) => miniPlayer = null;
            miniPlayer.Show();
        }
        else { miniPlayer.Show(); miniPlayer.Activate(); }
        SyncMiniPlayer();
    }

    private void SyncMiniPlayer()
    {
        if (miniPlayer is null || !miniPlayer.IsLoaded) return;
        Track? track = currentIndex >= 0 && currentIndex < tracks.Count ? tracks[currentIndex] : null;
        miniPlayer.UpdateTrack(track?.Title ?? "Ничего не играет", track?.Artist ?? "X-player",
            CoverImage?.Source, output?.PlaybackState == PlaybackState.Playing,
            reader?.CurrentTime.TotalSeconds ?? 0, reader?.TotalTime.TotalSeconds ?? 0);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private sealed class AudioOutputChoice(string name, int deviceNumber)
    {
        public int DeviceNumber { get; } = deviceNumber;
        public override string ToString() => name;
    }

    private sealed class LibraryState
    {
        public List<string> Tracks { get; set; } = new();
        public Dictionary<string, List<string>> Playlists { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Favorites { get; set; } = new();
        public List<string> History { get; set; } = new();
        public List<string> Queue { get; set; } = new();
        public PlayerPreferences Settings { get; set; } = new();
    }

    private sealed class PlayerPreferences
    {
        public double Volume { get; set; } = 80;
        public bool EqEnabled { get; set; } = true;
        public float[] Eq { get; set; } = [0, 0, 0, 0, 0];
        public bool Shuffle { get; set; }
        public string Repeat { get; set; } = "Off";
        public int OutputDevice { get; set; } = -1;
    }

    private enum RepeatMode { Off, All, One }
}