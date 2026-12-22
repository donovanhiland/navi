using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Navi.Core;

namespace Navi.App;

public sealed class UsageWindow : Window
{
    private readonly TextBlock headline = new() { Foreground = NaviTheme.Dim, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel table = new();
    private readonly NaviButton refresh = new("Refresh", primary: false);
    private int generation;
    private bool closed;

    public UsageWindow()
    {
        Title = "Navi Usage";
        Width = 460;
        Height = 480;
        MinWidth = 360;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = NaviTheme.WindowBackground;
        Foreground = NaviTheme.Text;
        FontFamily = NaviTheme.Font;
        FontSize = NaviTheme.FontSize;
        refresh.Click += (_, _) => _ = Load();
        var top = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = "Usage", FontSize = NaviTheme.PageTitleSize, FontWeight = FontWeights.Medium });
        titles.Children.Add(headline);
        top.Children.Add(titles);
        refresh.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(refresh, 1);
        top.Children.Add(refresh);
        var group = new Border
        {
            Background = NaviTheme.Group,
            BorderBrush = NaviTheme.SurfaceEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(NaviTheme.GroupRadius),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = table },
        };
        var layout = new DockPanel { Margin = new Thickness(24, 16, 24, 24) };
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(group);
        Content = layout;
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        PreviewKeyDown += OnKey;
        Closed += (_, _) => closed = true;
        _ = Load();
    }

    public void Open()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var ctrlW = e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control;
        if (e.Key == Key.F5 || (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.Control))
        {
            e.Handled = true;
            _ = Load();
            return;
        }
        if (e.Key != Key.Escape && !ctrlW) return;
        e.Handled = true;
        Close();
    }

    private async Task Load()
    {
        var mine = ++generation;
        headline.Text = "Loading…";
        refresh.IsEnabled = false;
        refresh.Opacity = 0.5;
        ShowMessage("Loading…");
        try
        {
            var summary = await Telemetry.FetchUsageAsync(CancellationToken.None).ConfigureAwait(true);
            if (closed || mine != generation) return;
            headline.Text = UsageText.Headline(summary);
            ShowFeatures(summary);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException)
        {
            ErrorLog.Write($"Usage totals failed: {error.Message}");
            if (closed || mine != generation) return;
            headline.Text = string.Empty;
            ShowMessage("Couldn't load usage. Check your connection.");
        }
        finally
        {
            if (mine == generation)
            {
                refresh.IsEnabled = true;
                refresh.Opacity = 1;
            }
        }
    }

    private void ShowMessage(string text)
    {
        table.Children.Clear();
        table.Children.Add(new TextBlock { Text = text, Foreground = NaviTheme.Dim, Margin = new Thickness(14, 16, 14, 16), TextWrapping = TextWrapping.Wrap });
    }

    private void ShowFeatures(UsageSummary summary)
    {
        if (summary.Features.Count == 0)
        {
            ShowMessage("No usage in the last 30 days");
            return;
        }
        table.Children.Clear();
        foreach (var feature in summary.Features)
        {
            if (table.Children.Count > 0) table.Children.Add(new Border { Height = 1, Background = NaviTheme.Divider, Margin = new Thickness(12, 0, 12, 0) });
            table.Children.Add(Line(UsageText.FeatureLabel(feature.Event), feature.Count.ToString("N0", CultureInfo.CurrentCulture)));
        }
        table.Children.Add(new TextBlock { Text = "Totals for everyone over the last 30 days", Foreground = NaviTheme.Dim, FontSize = NaviTheme.SmallFontSize, Margin = new Thickness(14, 10, 14, 12) });
    }

    private static DockPanel Line(string title, string count)
    {
        var line = new DockPanel { Margin = new Thickness(14, 8, 14, 8) };
        var number = new TextBlock { Text = count, Foreground = NaviTheme.Dim };
        DockPanel.SetDock(number, Dock.Right);
        line.Children.Add(number);
        line.Children.Add(new TextBlock { Text = title });
        return line;
    }
}
