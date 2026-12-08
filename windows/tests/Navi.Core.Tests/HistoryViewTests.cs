using Navi.Core;

namespace Navi.Core.Tests;

public class HistoryViewTests
{
    private static CaptureItem Item(CaptureKind kind, string? text, string? app = null) =>
        new(Guid.NewGuid(), kind, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, 1, false, text, text is null ? "a.png" : null, app, null, "h");

    [Fact]
    public void Line_breaks_show_as_return_marks() =>
        Assert.Equal("one ⏎ two ⏎ three", HistoryView.RowText(Item(CaptureKind.Text, "one\r\ntwo\n\nthree\n")));

    [Fact]
    public void Images_have_a_name() =>
        Assert.Equal("Screenshot", HistoryView.RowText(Item(CaptureKind.Screenshot, null)));

    [Fact]
    public void Scopes_split_the_kinds()
    {
        var items = new[] { Item(CaptureKind.Text, "a"), Item(CaptureKind.Screenshot, null), Item(CaptureKind.Image, null), Item(CaptureKind.Dictation, "d") };
        Assert.Equal(4, HistoryView.Filter(items, "", HistoryScope.All).Count);
        Assert.Single(HistoryView.Filter(items, "", HistoryScope.Text));
        Assert.Equal(2, HistoryView.Filter(items, "", HistoryScope.Images).Count);
        Assert.Single(HistoryView.Filter(items, "", HistoryScope.Dictation));
    }

    [Fact]
    public void Search_ignores_case_and_accents_and_reads_the_app()
    {
        var items = new[] { Item(CaptureKind.Text, "Ação rápida"), Item(CaptureKind.Text, "other", "Notepad") };
        Assert.Single(HistoryView.Filter(items, "acao", HistoryScope.All));
        Assert.Single(HistoryView.Filter(items, "notepad", HistoryScope.All));
        Assert.Empty(HistoryView.Filter(items, "zzq", HistoryScope.All));
    }
}
