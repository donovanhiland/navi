namespace Navi.Core;

public enum KeyRoute
{
    HotKey,
    Hook,
}

public sealed record PlannedKey(NaviAction Action, Shortcut Shortcut, KeyRoute Route);

public static class HotKeyPlan
{
    public static IReadOnlyList<PlannedKey> For(NaviSettings settings, IReadOnlySet<NaviAction> built)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(built);
        var keys = new List<PlannedKey>();
        foreach (var (action, shortcut) in KeyMap.For(settings.ShortcutStyle).OrderBy(x => x.Key))
        {
            if (!built.Contains(action) || shortcut.Then is not null) continue;
            if (IsSystemScreenshotKey(shortcut))
            {
                if (settings.BorrowScreenshotKeys) keys.Add(new(action, shortcut, KeyRoute.Hook));
                continue;
            }
            keys.Add(new(action, shortcut, shortcut.Modifiers.HasFlag(KeyModifiers.Win) ? KeyRoute.Hook : KeyRoute.HotKey));
        }
        return keys;
    }

    public static bool IsSystemScreenshotKey(Shortcut shortcut)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        return shortcut.Key == "PrtSc"
            || (shortcut.Key == "S" && shortcut.Modifiers == (KeyModifiers.Win | KeyModifiers.Shift));
    }
}
