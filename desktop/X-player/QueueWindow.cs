using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace XPlayer;

public sealed class QueueWindow : Window
{
    private readonly ObservableCollection<Track> queue;
    private readonly ListBox list;
    private readonly Action changed;

    public QueueWindow(ObservableCollection<Track> queue, Action changed)
    {
        this.queue = queue;
        this.changed = changed;
        Title = "X-player — очередь";
        Width = 430;
        Height = 560;
        MinWidth = 360;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(14, 18, 26));
        Foreground = Brushes.White;

        var root = new Grid { Margin = new Thickness(18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var heading = new TextBlock
        {
            Text = "ОЧЕРЕДЬ ВОСПРОИЗВЕДЕНИЯ",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(220, 228, 240)),
            Margin = new Thickness(2, 0, 0, 14)
        };
        Grid.SetRow(heading, 0);
        root.Children.Add(heading);

        list = new ListBox
        {
            ItemsSource = queue,
            Background = new SolidColorBrush(Color.FromRgb(25, 31, 43)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8)
        };
        Grid.SetRow(list, 1);
        root.Children.Add(list);

        var actions = new WrapPanel { Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(MakeButton("↑", () => Move(-1)));
        actions.Children.Add(MakeButton("↓", () => Move(1)));
        actions.Children.Add(MakeButton("Убрать", Remove));
        actions.Children.Add(MakeButton("Очистить", Clear));
        Grid.SetRow(actions, 2);
        root.Children.Add(actions);
        Content = root;
    }

    private Button MakeButton(string caption, Action action)
    {
        var button = new Button
        {
            Content = caption,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(43, 53, 70)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(70, 220, 230, 245)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(4, 0, 0, 0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        button.Click += (_, _) => action();
        return button;
    }

    private void Move(int offset)
    {
        int index = list.SelectedIndex;
        int target = index + offset;
        if (index < 0 || target < 0 || target >= queue.Count) return;
        queue.Move(index, target);
        list.SelectedIndex = target;
        changed();
    }

    private void Remove()
    {
        int index = list.SelectedIndex;
        if (index < 0 || index >= queue.Count) return;
        queue.RemoveAt(index);
        list.SelectedIndex = Math.Min(index, queue.Count - 1);
        changed();
    }

    private void Clear()
    {
        if (queue.Count == 0) return;
        queue.Clear();
        changed();
    }
}
