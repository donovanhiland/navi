using Navi.Core;

namespace Navi.Core.Tests;

public sealed class PasteLinesTests
{
    [Theory]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS", "", true, true)]
    [InlineData("ConsoleWindowClass", "", true, true)]
    [InlineData("Notepad", "Edit", true, false)]
    [InlineData("Notepad", "RichEditD2DPT", false, false)]
    [InlineData("#32770", "Edit", false, true)]
    [InlineData("WindowsForms10.Window.8.app", "WindowsForms10.EDIT.app.0.1", false, true)]
    [InlineData("Chrome_WidgetWin_1", "Chrome_RenderWidgetHostHWND", false, false)]
    public void Lines_join_in_terminals_and_one_line_fields(string window, string field, bool multiline, bool joins) =>
        Assert.Equal(joins, PasteLines.Joins(window, new PasteField(field, multiline)));
}
