using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Navi.Core;

if (args is ["--load-once", var target])
{
    var started = Stopwatch.GetTimestamp();
    var opened = new Inbox(target, 1_000_000);
    Console.WriteLine(Stopwatch.GetElapsedTime(started).TotalMilliseconds.ToString("R", CultureInfo.InvariantCulture));
    return opened.Items.Count > 0 ? 0 : 1;
}

var sizes = Option("--sizes", "200,1000,5000").Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
var iterations = int.Parse(Option("--iterations", "30"), CultureInfo.InvariantCulture);
var results = new List<Row>();
Console.WriteLine($"{"items",6} {"scenario",-32} {"median ms",10} {"p95 ms",10} {"min ms",10} {"runs",5}");
foreach (var size in sizes) new Scenarios(size, iterations, results).Run();

if (Option("--json", "") is { Length: > 0 } path) File.WriteAllText(path, JsonSerializer.Serialize(results));
return 0;

string Option(string name, string fallback)
{
    var at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : fallback;
}

internal sealed record Row(int Items, string Scenario, double Median, double P95, double Min, int Runs);

internal sealed class Scenarios(int size, int iterations, List<Row> results)
{
    private const int WarmUps = 3;
    private const int FewestRuns = 5;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(0.4);
    private const int ImageBytes = 1_500_000;
    private const int BurstLength = 10;
    private const string Vocabulary = "the quick meeting notes budget invoice quartz launch window release branch deploy coffee address phone project review update design screen capture history clipboard";
    private static readonly string[] Words = Vocabulary.Split(' ');
    private static readonly string[] OtherWords = ["привет", "работа", "会議", "予定", "ação", "naïve", "😀"];
    private static readonly System.Reflection.MethodInfo? FlushMethod = typeof(Inbox).GetMethod("Flush", Type.EmptyTypes);

    private readonly Random random = new(42);
    private readonly DateTimeOffset start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private int clock;

    public void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "navi-bench-" + Guid.NewGuid().ToString("N"));
        try
        {
            var directory = Path.Combine(root, "store");
            Seed(directory);
            Measure("load", () => new Inbox(directory, size + 100), _ => { });
            LoadCold(directory);
            Measure("first save after load", () => new Inbox(directory, size + 100), (Inbox inbox) => { Add(inbox); Flush(inbox); }, inbox => { inbox.Remove(inbox.Items.First(x => !x.Pinned).Id); Flush(inbox); });

            var roomy = new Inbox(directory, size + 100);
            CallAndTotal("add text", roomy, () => Text(400), (inbox, text) => inbox.AddText(text, CaptureKind.Text, "Notes", now: Now()), RemoveNewest);
            CallAndTotal("add 2 MB text", roomy, () => Text(2_000_000), (inbox, text) => inbox.AddText(text, CaptureKind.Text, "Notes", now: Now()), RemoveNewest);
            CallAndTotal("bump", roomy, Any(roomy, x => x.Text is not null && !x.Pinned), (inbox, item) => inbox.AddText(item.Text!, item.Kind, now: Now()), null);
            CallAndTotal("touch", roomy, Any(roomy, x => !x.Pinned), (inbox, item) => inbox.Touch(item.Id, Now()), null);
            CallAndTotal("pin", roomy, Any(roomy, _ => true), (inbox, item) => inbox.TogglePin(item.Id), null);
            CallAndTotal("remove", roomy, () => roomy.AddFile(Bytes(1000), "png", CaptureKind.Image, now: Now())!, (inbox, item) => inbox.Remove(item.Id), null);
            CallAndTotal("add image (1.5 MB)", roomy, () => Bytes(ImageBytes), (inbox, data) => inbox.AddFile(data, "png", CaptureKind.Image, now: Now()), RemoveNewest);
            CallAndTotal("add screenshot (1.5 MB)", roomy, () => Bytes(ImageBytes), (inbox, data) => inbox.AddFile(data, "png", CaptureKind.Screenshot, deduplicate: false, now: Now()), RemoveNewest);
            var known = Bytes(ImageBytes);
            roomy.AddFile(known, "png", CaptureKind.Image, now: Now());
            CallAndTotal("bump image (1.5 MB)", roomy, () => known, (inbox, data) => inbox.AddFile(data, "png", CaptureKind.Image, now: Now()), null);
            Measure("10 adds in a row, total", () => roomy, (Inbox inbox) => { for (var i = 0; i < BurstLength; i++) Add(inbox); Flush(inbox); }, inbox => { for (var i = 0; i < BurstLength; i++) RemoveNewest(inbox); Flush(inbox); });
            Flush(roomy);

            var full = new Inbox(directory, size - (size / 50));
            CallAndTotal("add when full", full, () => Text(400), (inbox, text) => inbox.AddText(text, CaptureKind.Text, "Notes", now: Now()), null);
            Flush(full);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private bool KeepGoing(int run, long began) =>
        run < WarmUps + FewestRuns || (run < iterations + WarmUps && Stopwatch.GetElapsedTime(began) < Budget);

    private static void Flush(Inbox inbox) => FlushMethod?.Invoke(inbox, null);

    private static void RemoveNewest(Inbox inbox) => inbox.Remove(inbox.Items.First(x => !x.Pinned).Id);

    private Func<CaptureItem> Any(Inbox inbox, Func<CaptureItem, bool> wanted) => () =>
    {
        while (true)
        {
            var item = inbox.Items[random.Next(inbox.Items.Count)];
            if (wanted(item)) return item;
        }
    };

    private void Add(Inbox inbox) => inbox.AddText(Text(400), CaptureKind.Text, "Notes", now: Now());

    private DateTimeOffset Now() => start.AddDays(300).AddSeconds(++clock);

    private void CallAndTotal<T>(string name, Inbox inbox, Func<T> prepare, Action<Inbox, T> action, Action<Inbox>? undo)
    {
        var calls = new List<double>();
        var totals = new List<double>();
        var began = Stopwatch.GetTimestamp();
        for (var i = 0; KeepGoing(i, began); i++)
        {
            var input = prepare();
            Flush(inbox);
            var started = Stopwatch.GetTimestamp();
            action(inbox, input);
            var call = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Flush(inbox);
            var total = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            undo?.Invoke(inbox);
            Flush(inbox);
            if (i < WarmUps) continue;
            calls.Add(call);
            totals.Add(total);
        }
        Report(name, calls);
        Report(name + ", total", totals);
    }

    private void Measure<T>(string name, Func<T> action, Action<T> after)
    {
        var times = new List<double>();
        var began = Stopwatch.GetTimestamp();
        for (var i = 0; KeepGoing(i, began); i++)
        {
            var started = Stopwatch.GetTimestamp();
            var value = action();
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            after(value);
            if (i >= WarmUps) times.Add(elapsed);
        }
        Report(name, times);
    }

    private void Measure<T>(string name, Func<T> prepare, Action<T> action, Action<T> after)
    {
        var times = new List<double>();
        var began = Stopwatch.GetTimestamp();
        for (var i = 0; KeepGoing(i, began); i++)
        {
            var input = prepare();
            var started = Stopwatch.GetTimestamp();
            action(input);
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            after(input);
            if (i >= WarmUps) times.Add(elapsed);
        }
        Report(name, times);
    }

    private void LoadCold(string directory)
    {
        var times = new List<double>();
        for (var i = 0; i < 6; i++)
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!, ["--load-once", directory]) { RedirectStandardOutput = true };
            using var process = Process.Start(info)!;
            var line = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (i > 0) times.Add(double.Parse(line, CultureInfo.InvariantCulture));
        }
        Report("load, new process", times);
    }

    private void Report(string name, List<double> times)
    {
        times.Sort();
        var row = new Row(size, name, times[times.Count / 2], times[(int)((times.Count - 1) * 0.95)], times[0], times.Count);
        results.Add(row);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{row.Items,6} {row.Scenario,-32} {row.Median,10:F4} {row.P95,10:F4} {row.Min,10:F4} {row.Runs,5}"));
    }

    private void Seed(string directory)
    {
        var files = Path.Combine(directory, "files");
        Directory.CreateDirectory(files);
        var items = new List<CaptureItem>(size);
        for (var i = 0; i < size; i++)
        {
            var id = NewId();
            var at = start.AddSeconds(-i * 60);
            var pinned = i < size / 50;
            if (i % 5 == 4)
            {
                var name = HistoryJson.IdString(id) + ".png";
                var data = Bytes(1000 + i);
                File.WriteAllBytes(Path.Combine(files, name), data);
                items.Add(new CaptureItem(id, i % 2 == 0 ? CaptureKind.Image : CaptureKind.Screenshot, at, at, 1, pinned, null, name, "Browser", null, Hash(data)));
            }
            else
            {
                var text = Text(random.Next(20, 4000), foreign: i % 20 == 0);
                items.Add(new CaptureItem(id, i % 7 == 0 ? CaptureKind.Dictation : CaptureKind.Text, at, at, random.Next(1, 9), pinned, text, null, "Notes", null, Hash(Encoding.UTF8.GetBytes(text))));
            }
        }
        File.WriteAllText(Path.Combine(directory, "history.json"), HistoryJson.Encode(items));
    }

    private static string Hash(byte[] data) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data));

    private Guid NewId() => new(Bytes(16));

    private byte[] Bytes(int count)
    {
        var data = new byte[count];
        random.NextBytes(data);
        return data;
    }

    private string Text(int length, bool foreign = false)
    {
        var text = new StringBuilder(length + 16);
        text.Append(CultureInfo.InvariantCulture, $"{random.Next()} ");
        while (text.Length < length)
        {
            text.Append(foreign && random.Next(3) == 0 ? OtherWords[random.Next(OtherWords.Length)] : Words[random.Next(Words.Length)]);
            text.Append(random.Next(12) == 0 ? ",\n" : " ");
        }
        return text.ToString();
    }
}
