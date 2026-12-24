namespace Navi.Core;

internal static class Series
{
    private static readonly HashSet<string> Plurals =
    [
        "apples", "oranges", "bananas", "grapes", "strawberries", "blueberries", "raspberries", "lemons", "limes", "peaches",
        "pears", "plums", "cherries", "mangoes", "mangos", "avocados", "tomatoes", "potatoes", "onions", "carrots", "peppers",
        "cucumbers", "mushrooms", "beans", "eggs", "cookies", "crackers", "chips", "noodles", "pickles", "olives", "nuts",
        "almonds", "walnuts", "peanuts", "bagels", "muffins", "donuts", "tortillas", "sausages", "burgers", "sandwiches",
        "shirts", "pants", "shoes", "socks", "hats", "jackets", "dogs", "cats", "birds", "chairs", "couches", "desks",
        "laptops", "tablets", "keyboards", "speakers", "cameras", "pens", "pencils", "notebooks", "batteries", "candles",
        "towels", "napkins", "forks", "knives", "spoons", "designers", "engineers", "developers", "photos", "spreadsheets",
        "folders",
    ];

    private static readonly Dictionary<string, HashSet<string>> Uncounted = new()
    {
        ["milk"] = ["bread", "tea", "coffee", "chocolate", "rice"],
        ["bread"] = ["flour", "crackers", "chips", "sandwiches"],
        ["yogurt"] = [],
        ["cereal"] = ["milk"],
        ["broccoli"] = ["cheese", "rice", "pasta", "noodles"],
    };

    private static readonly HashSet<string> Modifiers =
        ["water", "sugar", "flour", "salt", "lettuce", "spinach", "bacon", "ham", "juice", "soda", "butter", "cheese", "coffee", "tea", "rice", "pasta", "chicken", "beef", "chocolate"];

    private static readonly HashSet<string> Weekdays = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"];

    private static readonly HashSet<string> Months =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    private static readonly HashSet<string> Colors = ["red", "orange", "yellow", "green", "blue", "purple", "pink", "black", "white", "gray", "grey", "brown"];

    private static readonly HashSet<string> ColorPairs =
        ["red orange", "orange red", "yellow orange", "orange yellow", "yellow green", "green yellow", "blue green", "green blue", "blue purple", "blue gray", "blue grey", "red brown", "orange brown", "pink purple", "purple blue"];

    private delegate bool Pair(string first, string second);

    public static bool IsNoun(string word) => SpokenToken.Fold(word) is var folded && (Plurals.Contains(folded) || Uncounted.ContainsKey(folded) || Modifiers.Contains(folded));

    public static string Commas(string line)
    {
        var words = line.Split(' ');
        var index = 0;
        while (index < words.Length)
        {
            var past = Run(words, index, IsNoun, NounsStandApart);
            if (past == 0) past = Run(words, index, w => Weekdays.Contains(SpokenToken.Fold(w)), (_, _) => true);
            if (past == 0) past = Run(words, index, Months.Contains, (_, _) => true);
            if (past == 0) past = Run(words, index, Colors.Contains, (a, b) => !ColorPairs.Contains(a + " " + b));
            index = past == 0 ? index + 1 : past;
        }
        return string.Join(' ', words);
    }

    private static bool NounsStandApart(string first, string second)
    {
        var a = SpokenToken.Fold(first);
        return Plurals.Contains(a) || (Uncounted.TryGetValue(a, out var joins) && !joins.Contains(SpokenToken.Fold(second)));
    }

    private static int Run(string[] words, int start, Func<string, bool> belongs, Pair standApart)
    {
        var end = start;
        while (end < words.Length && belongs(words[end])) end++;
        if (end - start < 2 || end >= words.Length || words[end] is not ("and" or "or")) return 0;
        var last = end + 1;
        if (last < words.Length && words[last] is "some" or "a" or "an") last++;
        if (last >= words.Length || !belongs(words[last].TrimEnd('.', ',', '?', '!', ';', ':'))) return 0;
        for (var i = start; i + 1 < end; i++)
        {
            if (!standApart(words[i], words[i + 1])) return 0;
        }
        for (var i = start; i < end; i++) words[i] += ",";
        return last + 1;
    }
}
