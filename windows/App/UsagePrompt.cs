using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Navi.Core;

namespace Navi.App;

public static class UsageSharing
{
    public const string Question = "Share usage with the Navi team?";
    public const string Detail = "Navi sends how often you use each feature, plus your Navi and Windows version. Never what you copy, capture, or say. Everyone with Navi can see this list, with the name you give here.";
}

public sealed class UsagePrompt : Window
{
    private readonly SettingsStore store;
    private readonly NaviTextBox name;
    private bool answered;

    public UsagePrompt(SettingsStore store)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        Title = NaviPaths.AppName(Program.IsDev);
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = NaviTheme.WindowBackground;
        Foreground = NaviTheme.Text;
        FontFamily = NaviTheme.Font;
        FontSize = NaviTheme.FontSize;
        name = new NaviTextBox(store.Current.UsageName, "Your name (optional)") { MaxLength = TelemetryLog.MaxNameLength, Margin = new Thickness(0, 16, 0, 0) };
        var share = new NaviButton("Share", primary: true);
        var decline = new NaviButton("Don't Share", primary: false);
        share.Click += (_, _) => Answer(true);
        decline.Click += (_, _) => Answer(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        buttons.Children.Add(decline);
        buttons.Children.Add(share);
        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        stack.Children.Add(new TextBlock { Text = UsageSharing.Question, FontSize = 16, FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(new TextBlock { Text = UsageSharing.Detail, Foreground = NaviTheme.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), LineHeight = 19 });
        stack.Children.Add(name);
        stack.Children.Add(buttons);
        Content = stack;
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) => name.Focus();
        PreviewKeyDown += OnKey;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Answer(true);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Answer(bool share)
    {
        if (answered) return;
        answered = true;
        var chosen = TelemetryLog.CleanName(name.Text);
        store.Update(x => x with { ShareUsage = share, UsageName = chosen ?? x.UsageName, AskedAboutUsage = true });
        Close();
    }
}
