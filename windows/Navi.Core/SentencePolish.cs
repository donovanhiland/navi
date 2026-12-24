using System.Text.RegularExpressions;

namespace Navi.Core;

internal static class SentencePolish
{
    private const RegexOptions AnyCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Start = "(^|[.?!] )";
    private const string Subject = "(?:i|you|we|they|he|she|it|this|that)";
    private const string Aux = "(?:is|are|do|does|did|can|will|would|should|could|was|were|have|has)";
    private const int MostWordsInAQuestion = 25;

    private static readonly HashSet<string> Abbreviations =
        ["mr", "mrs", "ms", "dr", "st", "jr", "sr", "prof", "vs", "etc", "inc", "ltd", "approx", "dept", "est", "fig"];

    private static readonly (Regex Pattern, string Replacement)[] Marks =
    [
        (new(@"[ \t]+([,.?!;])(?=\s|$)"), "$1"),
        (new(@",(?: ?,)+"), ","),
        (new(@"([\w)”""])\.\.(?=\s|$)"), "$1."),
        (new(@"([\w)”""])\.([?!])"), "$1$2"),
        (new(@"([?!])[.,](?=\s|$)"), "$1"),
        (new(@",([.?!])(?=\s|$)"), "$1"),
    ];

    private static readonly (Regex Pattern, string Replacement)[] Commas =
    [
        (new(Start + @"(unfortunately|fortunately|meanwhile|therefore|furthermore|moreover|additionally|nevertheless|nonetheless|consequently|for example|for instance|in fact|in addition|in other words|on the other hand|in conclusion|to be honest|to be fair|first of all) (?!(?:for|enough|of|to|with|about|is|was|and|or|on|side)\b)(?=[\w""“\$#])", AnyCase), "$1$2, "),
        (new(Start + @"(however) (?=(?:the|there|there's|this|that's|it's|i'm|i've|i'd|we're|we've|they're|he's|she's|our|my|if|when|(?:i|we|they|he|she|it) (?:am|is|are|was|were|have|has|had|can|can't|cannot|could|couldn't|will|won't|would|wouldn't|should|shouldn't|do not|did not|didn't|don't|doesn't|isn't|wasn't|aren't|weren't|think|believe|still|also|really|never|might|must))\b(?!')(?![^.?!]*,))", AnyCase), "$1$2, "),
        (new(Start + @"(by the way) (?=(?:i|can|could|did|do|is|are|what|how|have|has|there's|thanks|if)\b(?![^.?!]*,))", AnyCase), "$1$2, "),
        (new(Start + @"(yes|yeah|yep|no|nope|okay|ok|well|sure) (?=(?:i|i'm|i'll|i've|i'd|we|we're|we'll|we've|it's|that's|he's|she's|they're|let's|you're|you can|that works|it is|it was)\b)", AnyCase), "$1$2, "),
        (new(Start + @"([Hh]i|[Hh]ey|[Hh]ello|[Gg]ood morning|[Gg]ood afternoon|[Gg]ood evening) ((?!(?:I|How|What|When|Where|Why|Who|Can|Could|Would|Will|Are|Is|Do|Did|This|That|It|We|You|Just|Thanks|The|My|So|If|Let|Please|Quick|Good)\b)[A-Z][a-z]+|there|everyone|everybody|all|team|guys|folks) (?=(?:I|I'm|I've|I'll|I'd|how|what|what's|when|where|why|just|quick|thanks|thank|please|let's|hope|it's|this is|we|we're|we've|we'll|(?:can|could|would|will|did|do|are|have|were) (?:you|we|I|they))\b)"), "$1$2 $3, "),
    ];

    private static readonly Regex QuestionOpener = new(@"^(?:(?:so|and|but|okay|ok|hey|hi|hello|well|also|yeah|yes|no|wait|sorry|please|quick question),? |(?:now|then), ){0,2}(?:(?:hi |hey |hello )?[\w'’]+, )?", AnyCase);

    private static readonly Regex[] Questions =
    [
        new(@"^(?:can|could|would|will|can't|couldn't|wouldn't|won't) (?:i|you|we|they|he|she|it|this|there|anyone|someone|the|my|your|our|these|those)\b", AnyCase),
        new(@"^(?:do|did|don't|didn't) (?:we|they|i)\b|^(?:do|did|didn't) you\b|^(?:does|did|doesn't|didn't) (?:he|she|it|this|that|the|my|your|our|anyone|everyone)\b", AnyCase),
        new(@"^(?:is|are|was|isn't|aren't|wasn't|weren't) (?:you|we|they|he|she|it|this|that|these|those|anyone|everyone)\b|^were (?:you|we|they|these|those) (?!to\b)|^am i\b|^(?:is|are) (?:there|your)\b|^(?:was|were) there (?:a|an|any|anything|some)\b|^are the\b|^is the (?!best\b|worst\b|first\b|last\b|same\b|only\b|one\b|most\b|reason\b|case\b)", AnyCase),
        new(@"^(?:have|haven't) (?:you|we|they|i)\b|^(?:has|hasn't) (?:he|she|it|this|that|anyone|everyone|the|your|my|our)\b", AnyCase),
        new(@"^(?:should|shouldn't) (?:i|we|they|he|she|it)\b|^may i\b", AnyCase),
        new($@"^(?:what|where|when|why|how) (?:do|does|did|don't|doesn't|didn't|can|can't|could|should|would|will|have|has) {Subject}\b", AnyCase),
        new(@"^who (?:do|does|did|can|could|should|would|will|have|has) (?:i|you|we|they|he|she)\b|^who (?:did|does) (?:it|this|that)$", AnyCase),
        new($@"^how (?:much|many|long|often|far|old|big|soon|fast|late|hard)(?: \w+){{0,2}} {Aux} (?:{Subject}|there|the|your)\b", AnyCase),
        new($@"^(?:what|which) (?:time|day|date|year|color|colour|size|version|one|ones|way|file|page|team|city|part|number|name|price|plan|option) {Aux} (?:{Subject}|there|the|your)\b", AnyCase),
        new(@"^(?:how about|what about|what if|how come|why not)\b", AnyCase),
        new(@", (?:(?:is|are|was|were|do|does|did|could|would|should|have|has)n't|won't|can't) (?:i|you|we|they|he|she|it|there|that)$|, don't you think$", AnyCase),
        new(@"^(?!.*\bleft, right$)(?:\S+ ){2,}\S+, right$", AnyCase),
    ];

    private static readonly Regex OpenQuestion = new(@"^(?:what|who|where|when|why|how)(?:['’]s| is| are| was| were) (?!(?:once|needed|required|important|clear|certain|interesting|strange|true|known|more|worse|better|done)\b)|^(?:what|where|when|why|how) (?:do|does|did|can|could|should|would|will|have|has) (?:the|my|your|our|there|these|those|anyone|people)\b", AnyCase);
    private static readonly Regex SecondVerb = new(@"^\S+(?: is| are| was| were)?\b.*(?: (?:is|are|was|were|isn't|aren't|wasn't|means|meant)\b|\w['’]s (?!(?:name|house|office|car|phone|birthday|email)\b))", AnyCase);
    private static readonly Regex NewThought = new(@", (?:i|i'm|i'll|i'd|i've|we|we're|we'll|we'd|we've|he|she|they|they're|it|it's|that's|you|you're|you'll|but|so|because|if|otherwise|then|let's|just|tell|no|yes)\b", AnyCase);
    private static readonly Regex NotAQuestion = new(@"^(?:do you know what,|what's up\b.*,)", AnyCase);

    private static readonly Regex Agreement = new(@"\bso $", AnyCase);
    private static readonly Regex WhWord = new(@"^(?:what|who|where|when|why|how|which)\b", AnyCase);
    private static readonly Regex NameOnly = new(@"^(?!hi |hey |hello )[\w'’]+, $", AnyCase);
    private static readonly Regex Relative = new(@"^(?:who|which|where|when)\b", AnyCase);

    public static string Format(string text) => string.Join('\n', text.Split('\n').Select(FormatLine));

    private static string FormatLine(string line)
    {
        if (line.Length == 0) return line;
        foreach (var (pattern, replacement) in Marks) line = pattern.Replace(line, replacement);
        line = Series.Commas(line);
        foreach (var (pattern, replacement) in Commas) line = pattern.Replace(line, replacement);
        var sentences = Sentences(line);
        return string.Concat(sentences.Select((sentence, i) => Ended(i == 0 ? sentence : DictationFormatter.CapitalizingWord(sentence))));
    }

    private static List<string> Sentences(string line)
    {
        var sentences = new List<string>();
        var start = 0;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] != ' ' || i == start || !EndsSentence(line[start..i])) continue;
            while (i + 1 < line.Length && line[i + 1] == ' ') i++;
            sentences.Add(line[start..(i + 1)]);
            start = i + 1;
        }
        if (start < line.Length) sentences.Add(line[start..]);
        return sentences;
    }

    private static bool EndsSentence(string text)
    {
        if (text[^1] is '?' or '!') return true;
        if (text[^1] != '.' || text.EndsWith("..", StringComparison.Ordinal)) return false;
        var word = SpokenToken.Fold(text[(text.LastIndexOf(' ') + 1)..^1]).TrimStart('(', '“', '"');
        if (word.Contains('.', StringComparison.Ordinal) && word.Any(char.IsLetter) && word.Split('.').All(p => p.Length <= 1)) return false;
        return !Abbreviations.Contains(word) && !(word.Length == 1 && char.IsLetter(word[0]) && word != "i");
    }

    private static string Ended(string sentence)
    {
        var body = sentence.TrimEnd(' ');
        var bare = body.EndsWith('.') && !body.EndsWith("..", StringComparison.Ordinal) ? body[..^1] : body;
        if (bare.Length == 0 || !char.IsLetterOrDigit(bare[^1]) || !IsQuestion(bare)) return sentence;
        return bare + "?" + sentence[body.Length..];
    }

    internal static bool IsQuestion(string sentence)
    {
        var text = sentence.Replace('’', '\'');
        if (text.StartsWith("- ", StringComparison.Ordinal)) text = text[2..];
        if (text.IndexOfAny(['“', '"', ':', ';']) >= 0) return false;
        var opener = QuestionOpener.Match(text).Length;
        foreach (var start in new[] { opener, 0 })
        {
            var rest = text[start..];
            var words = rest.Split(' ').Length;
            if (start > 0 && ((Agreement.IsMatch(text[..start]) && words <= 4 && !WhWord.IsMatch(rest)) || (NameOnly.IsMatch(text[..start]) && Relative.IsMatch(rest)))) continue;
            if (words is < 2 or > MostWordsInAQuestion || NewThought.IsMatch(rest) || NotAQuestion.IsMatch(rest)) continue;
            if (Questions.Any(q => q.IsMatch(rest))) return true;
            if (OpenQuestion.Match(rest) is { Success: true } open && !SecondVerb.IsMatch("x " + rest[open.Length..])) return true;
        }
        return false;
    }
}
