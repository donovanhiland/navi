using Navi.Core;

namespace Navi.Core.Tests;

public sealed class CaptureKeysTests
{
    private static readonly HashSet<NaviAction> Built =
        [NaviAction.CaptureArea, NaviAction.CaptureWindow, NaviAction.CaptureFullscreen, NaviAction.MenuAtMouse];

    private static string Describe(IEnumerable<PlannedKey> keys) =>
        string.Join("; ", keys.Select(k => $"{k.Action} {k.Shortcut.Display} {k.Route}"));

    [Fact]
    public void WindowsKeysBorrowTheScreenshotKeysThroughTheHook()
    {
        var keys = HotKeyPlan.For(new NaviSettings(), Built);
        Assert.Equal(
            "CaptureArea Win+Shift+S Hook; CaptureFullscreen PrtSc Hook; MenuAtMouse Ctrl+Alt+Shift+N HotKey",
            Describe(keys));
    }

    [Fact]
    public void TurningBorrowOffLeavesTheWindowsKeysToWindows()
    {
        var keys = HotKeyPlan.For(new NaviSettings { BorrowScreenshotKeys = false }, Built);
        Assert.Equal("MenuAtMouse Ctrl+Alt+Shift+N HotKey", Describe(keys));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MacStyleKeysAreOrdinaryHotKeys(bool borrow)
    {
        var keys = HotKeyPlan.For(new NaviSettings { ShortcutStyle = ShortcutStyle.MacStyle, BorrowScreenshotKeys = borrow }, Built);
        Assert.Equal(
            "CaptureArea Ctrl+Shift+4 HotKey; CaptureFullscreen Ctrl+Shift+3 HotKey; MenuAtMouse Ctrl+Alt+Shift+N HotKey",
            Describe(keys));
    }

    [Fact]
    public void ActionsNotBuiltYetTakeNoKeys()
    {
        var keys = HotKeyPlan.For(new NaviSettings(), new HashSet<NaviAction> { NaviAction.MenuAtMouse });
        Assert.Equal("MenuAtMouse Ctrl+Alt+Shift+N HotKey", Describe(keys));
    }

    [Theory]
    [InlineData(KeyModifiers.None, "PrtSc", true)]
    [InlineData(KeyModifiers.Ctrl, "PrtSc", true)]
    [InlineData(KeyModifiers.Win | KeyModifiers.Shift, "S", true)]
    [InlineData(KeyModifiers.Win, "S", false)]
    [InlineData(KeyModifiers.Ctrl | KeyModifiers.Shift, "4", false)]
    public void SystemScreenshotKeys(KeyModifiers modifiers, string key, bool expected) =>
        Assert.Equal(expected, HotKeyPlan.IsSystemScreenshotKey(new Shortcut(modifiers, key)));

    [Fact]
    public void DragInAnyDirectionGivesTheSameBox()
    {
        var expected = new PixelRect(10, 20, 91, 51);
        Assert.Equal(expected, Selection.FromDrag(10, 20, 100, 70));
        Assert.Equal(expected, Selection.FromDrag(100, 70, 10, 20));
        Assert.Equal(expected, Selection.FromDrag(10, 70, 100, 20));
    }

    [Theory]
    [InlineData(0, 0, 4, 4, false)]
    [InlineData(0, 0, 5, 0, true)]
    [InlineData(0, 0, 0, -5, true)]
    public void SmallMovesAreClicksNotDrags(int x1, int y1, int x2, int y2, bool expected) =>
        Assert.Equal(expected, Selection.IsDrag(x1, y1, x2, y2));

    [Fact]
    public void ClampKeepsTheBoxOnTheScreen()
    {
        var screen = new PixelRect(-1920, 0, 3840, 1080);
        Assert.Equal(new PixelRect(1800, 1000, 120, 80), Selection.Clamp(new PixelRect(1800, 1000, 500, 500), screen));
        Assert.Equal(new PixelRect(-1920, 0, 20, 10), Selection.Clamp(new PixelRect(-2000, -5, 100, 15), screen));
        Assert.True(Selection.Clamp(new PixelRect(5000, 0, 10, 10), screen).IsEmpty);
    }

    [Fact]
    public void SizeLabelUsesPixels() => Assert.Equal("640 × 480", Selection.SizeLabel(new PixelRect(3, 4, 640, 480)));
}

public class HistoryKeyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Win_V_goes_through_the_hook_whatever_the_screenshot_setting(bool borrow)
    {
        var keys = HotKeyPlan.For(new NaviSettings { BorrowScreenshotKeys = borrow }, new HashSet<NaviAction> { NaviAction.OpenHistory });
        var key = Assert.Single(keys);
        Assert.Equal(KeyRoute.Hook, key.Route);
        Assert.Equal("Win+V", key.Shortcut.Display);
    }
}
