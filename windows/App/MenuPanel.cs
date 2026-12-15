using System.Windows;
using System.Windows.Controls;
using Navi.Core;

namespace Navi.App;

public sealed class MenuPanel : NaviPopup
{
    private readonly Func<MenuCommand, bool> isBuilt;
    private readonly Action<MenuCommand> run;
    private readonly IReadOnlyDictionary<MenuCommand, Action> rightClicks;

    public MenuPanel(IReadOnlyList<MenuEntry> entries, Func<MenuCommand, bool> isBuilt, Action<MenuCommand> run, double width = NaviTheme.MenuWidth, IReadOnlyDictionary<MenuCommand, Action>? rightClicks = null)
        : base(width)
    {
        ArgumentNullException.ThrowIfNull(entries);
        this.isBuilt = isBuilt ?? throw new ArgumentNullException(nameof(isBuilt));
        this.run = run ?? throw new ArgumentNullException(nameof(run));
        this.rightClicks = rightClicks ?? new Dictionary<MenuCommand, Action>();
        foreach (var entry in entries) Rows.Children.Add(RowFor(entry));
    }

    private Border RowFor(MenuEntry entry)
    {
        if (entry.IsSeparator) return PanelRows.Separator();
        if (entry.Submenu is { } submenu)
        {
            Border? row = null;
            row = PanelRows.Row(entry.Title, PanelRows.Shortcut("›"), () => OpenChild(new MenuPanel(submenu, isBuilt, run, 160, rightClicks), row!), submenu.Any(e => isBuilt(e.Command)));
            row.MouseEnter += (_, _) => { if (submenu.Any(e => isBuilt(e.Command))) OpenChild(new MenuPanel(submenu, isBuilt, run, 160, rightClicks), row); };
            return row;
        }
        var enabled = isBuilt(entry.Command);
        Action? rightClick = null;
        if (rightClicks.TryGetValue(entry.Command, out var alternate))
        {
            rightClick = () =>
            {
                CloseAll();
                alternate();
            };
        }
        var item = PanelRows.Row(entry.Title, PanelRows.Shortcut(entry.Shortcut), () =>
        {
            CloseAll();
            run(entry.Command);
        }, enabled, rightClick);
        if (!enabled) item.ToolTip = "Not built yet on Windows";
        item.MouseEnter += (_, _) => Child?.Close();
        return item;
    }
}
