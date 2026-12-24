using Navi.Core;

namespace Navi.Core.Tests;

public sealed class SettingsPagesTests
{
    [Fact]
    public void SidebarMatchesTheMacOrder()
    {
        Assert.Equal(
            ["Capture", "Talk to Type", "Vocabulary", "History", "General", "Permissions", "About"],
            SettingsPages.All.Select(SettingsPages.Title));
    }

    [Fact]
    public void TalkToTypeOptionsShowOnlyWhileItIsOn()
    {
        Assert.True(SettingsPages.ShowsTalkToTypeOptions(new NaviSettings { TalkToType = true }));
        Assert.False(SettingsPages.ShowsTalkToTypeOptions(new NaviSettings { TalkToType = false }));
    }
}
