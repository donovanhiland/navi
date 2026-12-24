using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Navi.Core;

namespace Navi.App;

public sealed class HistoryRow : Border
{
    private const int ShortcutRows = 9;
    private const double TextHeight = 26;
    private const double ImageHeight = 46;

    private static readonly Brush TagFill = Frozen(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    private static readonly Brush MiniFill = Frozen(Color.FromRgb(0x33, 0x33, 0x33));
    private static readonly Brush Amber = Frozen(Color.FromRgb(0xF5, 0x9E, 0x0B));

    private readonly DockPanel line = new() { LastChildFill = true };
    private readonly TextBlock? key;
    private readonly TextBlock label = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private TextBlock? pin;
    private Border? tag;
    private Border? mini;
    private CaptureItem? item;
    private bool? highlighted;

    public HistoryRow(int index)
    {
        Margin = new Thickness(5, 0, 5, 0);
        Padding = new Thickness(10, 0, 10, 0);
        CornerRadius = new CornerRadius(NaviTheme.RowRadius);
        Cursor = Cursors.Hand;
        if (index < ShortcutRows)
        {
            key = new TextBlock { Text = $"Ctrl+{index + 1}", FontSize = NaviTheme.SmallFontSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(key, Dock.Right);
            line.Children.Add(key);
        }
        line.Children.Add(label);
        Child = line;
    }

    public static double HeightOf(CaptureItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return IsImage(item) ? ImageHeight : TextHeight;
    }

    public void Bind(CaptureItem next, bool selected)
    {
        ArgumentNullException.ThrowIfNull(next);
        Visibility = Visibility.Visible;
        if (!ReferenceEquals(item, next))
        {
            item = next;
            Fill(next);
        }
        Highlight(selected);
    }

    public void Release()
    {
        Visibility = Visibility.Collapsed;
        item = null;
        if (mini?.Child is Image image) image.Source = null;
    }

    public void Highlight(bool on)
    {
        if (highlighted == on) return;
        highlighted = on;
        Background = on ? NaviTheme.Accent : Brushes.Transparent;
        label.Foreground = on ? Brushes.White : NaviTheme.Text;
        if (key is not null) key.Foreground = on ? Brushes.White : NaviTheme.Dim;
        if (pin is not null) pin.Foreground = on ? Brushes.White : Amber;
    }

    public void ShowThumbnail(HistoryThumbnails thumbnails)
    {
        ArgumentNullException.ThrowIfNull(thumbnails);
        if (item is not null && IsImage(item) && mini?.Child is Image image) image.Source = thumbnails.Get(item);
    }

    private static bool IsImage(CaptureItem item) => item.FileName is not null && item.Text is null;

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void Fill(CaptureItem next)
    {
        var isImage = IsImage(next);
        Height = HeightOf(next);
        label.Text = HistoryView.RowText(next);
        if (next.Pinned && pin is null)
        {
            pin = new TextBlock { Text = "Pinned", FontSize = 11, Foreground = highlighted == true ? Brushes.White : Amber, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(pin, Dock.Right);
            line.Children.Insert(key is null ? 0 : 1, pin);
        }
        if (pin is not null) pin.Visibility = next.Pinned ? Visibility.Visible : Visibility.Collapsed;
        var kind = next.Kind switch
        {
            CaptureKind.Dictation => "Dictation",
            CaptureKind.Recording => "MP4",
            _ => null,
        };
        if (kind is not null && tag is null)
        {
            tag = new Border { Background = TagFill, CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { FontSize = 10 } };
            DockPanel.SetDock(tag, Dock.Right);
            line.Children.Insert(line.Children.Count - (mini is null ? 1 : 2), tag);
        }
        if (tag is not null)
        {
            tag.Visibility = kind is null ? Visibility.Collapsed : Visibility.Visible;
            if (kind is not null) ((TextBlock)tag.Child).Text = kind;
        }
        if (isImage && mini is null)
        {
            mini = new Border { Width = 64, Height = 38, CornerRadius = new CornerRadius(4), Background = MiniFill, Margin = new Thickness(0, 0, 8, 0), ClipToBounds = true, Child = new Image { Stretch = Stretch.UniformToFill } };
            DockPanel.SetDock(mini, Dock.Left);
            line.Children.Insert(line.Children.Count - 1, mini);
        }
        if (mini is null) return;
        mini.Visibility = isImage ? Visibility.Visible : Visibility.Collapsed;
        ((Image)mini.Child).Source = null;
    }
}
