namespace Navi.Core;

public enum SettingsPage
{
    Capture,
    TalkToType,
    Vocabulary,
    History,
    General,
    Permissions,
    About,
}

public static class SettingsPages
{
    public static IReadOnlyList<SettingsPage> All { get; } =
    [
        SettingsPage.Capture,
        SettingsPage.TalkToType,
        SettingsPage.Vocabulary,
        SettingsPage.History,
        SettingsPage.General,
        SettingsPage.Permissions,
        SettingsPage.About,
    ];

    public static string Title(SettingsPage page) => page switch
    {
        SettingsPage.Capture => "Capture",
        SettingsPage.TalkToType => "Talk to Type",
        SettingsPage.Vocabulary => "Vocabulary",
        SettingsPage.History => "History",
        SettingsPage.General => "General",
        SettingsPage.Permissions => "Permissions",
        SettingsPage.About => "About",
        _ => throw new ArgumentOutOfRangeException(nameof(page), page, null),
    };

    public static bool ShowsTalkToTypeOptions(NaviSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.TalkToType;
    }
}
