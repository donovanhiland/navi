using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Navi.Core;

namespace Navi.App;

public sealed class VocabularyPage : StackPanel, IDisposable
{
    private readonly VocabularyStore store;
    private readonly TextBox draft = new()
    {
        Background = Brushes.Transparent,
        Foreground = NaviTheme.Text,
        CaretBrush = NaviTheme.Text,
        BorderThickness = new Thickness(0),
        VerticalContentAlignment = VerticalAlignment.Center,
        MaxLength = Vocabulary.MaxTermLength,
    };
    private readonly TextBlock prompt = new()
    {
        Text = "Add a name or word",
        Foreground = NaviTheme.Dim,
        IsHitTestVisible = false,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(3, 0, 0, 0),
    };
    private readonly Border add = PanelRows.SmallButton("Add");
    private readonly TextBlock summary = new() { Foreground = NaviTheme.SectionTitle, FontSize = NaviTheme.SmallFontSize, Margin = new Thickness(4, -10, 0, 16) };
    private readonly StackPanel words = new();
    private string shown = "?";

    public VocabularyPage(VocabularyStore store)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        AutomationProperties.SetName(draft, "New Word");
        AutomationProperties.SetName(add, "Add");
        draft.TextChanged += (_, _) => ShowDraft();
        draft.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Add();
        };
        add.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Add();
        };
        var row = new Grid { Margin = new Thickness(10, 8, 12, 8), MinHeight = 28 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(prompt);
        row.Children.Add(draft);
        Grid.SetColumn(add, 1);
        row.Children.Add(add);
        Children.Add(Card(row));
        Children.Add(summary);
        Children.Add(new TextBlock { Text = "Words", FontWeight = FontWeights.Medium, Foreground = NaviTheme.SectionTitle, Margin = new Thickness(4, 4, 0, 6) });
        Children.Add(Card(words));
        store.Changed += OnChanged;
        ShowDraft();
        ShowWords();
    }

    public void Dispose() => store.Changed -= OnChanged;

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ShowWords);

    private void Add()
    {
        if (!store.Add(draft.Text)) return;
        draft.Clear();
        draft.Focus();
    }

    private void ShowDraft()
    {
        prompt.Visibility = draft.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        add.Opacity = Vocabulary.Cleaned(draft.Text) is null ? 0.5 : 1;
    }

    private void ShowWords()
    {
        var list = store.Current;
        var added = list.Added.ToList();
        var learned = list.Learned.ToList();
        var key = string.Join('\n', added.Concat(learned).Select(t => $"{t.Source} {t.Text}"));
        if (key == shown) return;
        shown = key;
        summary.Text = $"{added.Count} added, {learned.Count} learned.";
        words.Children.Clear();
        foreach (var term in added.Concat(learned))
        {
            if (words.Children.Count > 0) words.Children.Add(new Border { Height = 1, Background = NaviTheme.Divider, Margin = new Thickness(12, 0, 12, 0) });
            words.Children.Add(Row(term));
        }
        if (words.Children.Count == 0)
        {
            words.Children.Add(new TextBlock { Text = "Words you add or copy often show up here", Foreground = NaviTheme.Dim, Margin = new Thickness(12, 13, 12, 13) });
        }
    }

    private Grid Row(VocabularyTerm term)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = term.Text, TextTrimming = TextTrimming.CharacterEllipsis });
        var isLearned = term.Source == VocabularySource.Learned;
        if (isLearned) text.Children.Add(new TextBlock { Text = "Learned", Foreground = NaviTheme.Dim, FontSize = NaviTheme.SmallFontSize });
        var remove = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(6),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = isLearned ? "Remove; Navi will not learn it again" : "Remove",
            Child = new TextBlock { Text = "\uECC9", FontFamily = NaviTheme.Icons, FontSize = 14, Foreground = NaviTheme.Dim },
        };
        AutomationProperties.SetName(remove, $"Remove {term.Text}");
        remove.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            store.Remove(term.Id);
        };
        var grid = new Grid { MinHeight = 44, Margin = new Thickness(12, 0, 6, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(text);
        Grid.SetColumn(remove, 1);
        grid.Children.Add(remove);
        return grid;
    }

    private static Border Card(UIElement child) => new()
    {
        Background = NaviTheme.Group,
        BorderBrush = NaviTheme.SurfaceEdge,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(NaviTheme.GroupRadius),
        Margin = new Thickness(0, 0, 0, 18),
        Child = child,
    };
}
