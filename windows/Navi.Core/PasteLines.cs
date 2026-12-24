namespace Navi.Core;

public readonly record struct PasteField(string ClassName, bool Multiline);

public static class PasteLines
{
    private static readonly HashSet<string> Terminals = new(StringComparer.OrdinalIgnoreCase)
    {
        "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "PseudoConsoleWindow", "mintty", "PuTTY", "KiTTY",
        "org.wezfurlong.wezterm", "VirtualConsoleClass", "ConEmuMainClass", "TMobaXtermForm",
    };

    public static bool Joins(string windowClass, PasteField field) =>
        Terminals.Contains(windowClass) || (!field.Multiline && IsEdit(field.ClassName));

    private static bool IsEdit(string name) =>
        name.Equals("Edit", StringComparison.OrdinalIgnoreCase) || name.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase);
}
