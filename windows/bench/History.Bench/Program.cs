using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Navi.Core;

namespace Navi.History.Bench;

internal static class Program
{
    private const string Inside = "--inside";
    private const int MainPicture = 60;
    private const int FirstScreen = 6;
    private const int QuickWarmup = 2000;
    private static readonly string[] Words = ["the", "meeting", "Budget", "quarter", "review", "draft", "window", "server", "Please", "update", "invoice", "number", "report", "design", "before", "after", "nothing", "between", "release", "plan"];
    private static readonly string[] Foreign = ["ação", "não", "Привет", "встреча", "会議", "資料", "コピー", "اجتماع", "बैठक", "😀", "I’m", "“ok”"];

    [STAThread]
    private static int Main(string[] args)
    {
        if (!args.Contains(Inside)) return HiddenDesktop.Run(args.Append(Inside));
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        Console.OutputEncoding = Encoding.UTF8;
        var sizes = Option(args, "--sizes", "200,1000,5000").Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        Run(sizes, Option(args, "--snapshots", ""));
        return 0;
    }

    private static string Option(string[] args, string name, string fallback)
    {
        var at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : fallback;
    }

    private static void Run(int[] sizes, string snapshots)
    {
        var root = Path.Combine(Path.GetTempPath(), "navi-history-bench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var large = Picture(2560, 1600);
            var small = Picture(800, 600);
            foreach (var size in sizes)
            {
                foreach (var mixed in new[] { false, true })
                {
                    var directory = Path.Combine(root, $"{size}-{mixed}");
                    Seed(directory, size, mixed, large, small);
                    var inbox = new Inbox(directory, size + 100);
                    Core(inbox, directory, size, mixed);
                    if (!mixed) Picker(inbox, size, snapshots);
                }
            }
        }
        finally
        {
            Dispatcher.CurrentDispatcher.InvokeShutdown();
            Remove(root);
        }
    }

    private static void Core(Inbox inbox, string directory, int size, bool mixed)
    {
        var name = mixed ? "mixed" : "ascii";
        var runs = Math.Max(20, 20_000 / size);
        (string Label, string Query)[] queries = [("common", "the"), ("rare", "quartz"), ("none", "zzqxv"), ("accent", "ação"), ("phrase", "budget review")];
        foreach (var (label, query) in queries)
        {
            Measure($"filter {name} {label}", size, runs, () => PickerDriver.Filter(inbox, query, HistoryScope.All).Count);
        }
        foreach (var (label, query) in queries.Take(3))
        {
            Measure($"Inbox.Search {name} {label}", size, runs, () => inbox.Search(query).Count);
        }
        Measure($"filter {name} scope images", size, runs, () => PickerDriver.Filter(inbox, "", HistoryScope.Images).Count, warm: QuickWarmup);
        Measure($"filter {name} no query", size, runs, () => PickerDriver.Filter(inbox, "", HistoryScope.All).Count, warm: QuickWarmup);
        var cold = Enumerable.Range(0, 8).Select(_ => new Inbox(directory, size + 100)).ToList();
        var next = 0;
        Measure($"first search {name} none", size, cold.Count - 1, () => PickerDriver.Filter(cold[next++], "zzqxv", HistoryScope.All).Count, warm: 1);
    }

    private static void Picker(Inbox inbox, int size, string snapshots)
    {
        using var driver = new PickerDriver(inbox);
        driver.Open();
        Settle(TimeSpan.FromSeconds(1));
        if (snapshots.Length > 0) Snapshot(driver.Window, Path.Combine(snapshots, $"open-{size}.png"));
        driver.Close();
        Idle();
        var opens = new List<double>();
        for (var i = 0; i < 12; i++)
        {
            var started = Stopwatch.GetTimestamp();
            driver.Open();
            if (i >= 2) opens.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            Idle();
            driver.Close();
            Idle();
        }
        Report("open picker", size, opens, 0);
        driver.Open();
        Idle();
        var search = Find<TextBox>(driver.Window)!;
        var shown = new List<double>();
        var settled = new List<double>();
        for (var i = 0; i < 4; i++)
        {
            foreach (var text in new[] { "b", "bu", "bud", "budg", "budge", "budget", "budg", "", "zzqxv", "" })
            {
                var started = Stopwatch.GetTimestamp();
                search.Text = text;
                driver.Window.UpdateLayout();
                var first = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, () => { });
                if (i == 0) continue;
                shown.Add(first);
                settled.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }
        Report("type a key, rows laid out", size, shown, 0);
        Report("type a key, window idle again", size, settled, 0);
        if (snapshots.Length > 0)
        {
            search.Text = "budget";
            Idle();
            Snapshot(driver.Window, Path.Combine(snapshots, $"search-{size}.png"));
            search.Text = "";
            Idle();
        }
        var arrows = new List<double>();
        var arrowsIdle = new List<double>();
        for (var i = 0; i < 60; i++)
        {
            var started = Stopwatch.GetTimestamp();
            Press(driver.Window, i / 15 % 2 == 0 ? Key.Down : Key.Up);
            driver.Window.UpdateLayout();
            var first = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, () => { });
            if (i < 15) continue;
            arrows.Add(first);
            arrowsIdle.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        Report("arrow key, row highlighted", size, arrows, 0);
        Report("arrow key, window idle again", size, arrowsIdle, 0);
        var scopes = new List<double>();
        for (var i = 0; i < 12; i++)
        {
            var started = Stopwatch.GetTimestamp();
            Press(driver.Window, Key.Tab);
            driver.Window.UpdateLayout();
            if (i >= 4) scopes.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            Settle(TimeSpan.FromSeconds(1));
        }
        Report("change scope", size, scopes, 0);
        if (snapshots.Length > 0)
        {
            Press(driver.Window, Key.Tab);
            Press(driver.Window, Key.Tab);
            Settle(TimeSpan.FromSeconds(1));
            Snapshot(driver.Window, Path.Combine(snapshots, $"images-{size}.png"));
        }
        driver.Close();
        Idle();
        Thumbnails(driver, inbox, size);
    }

    private static void Thumbnails(PickerDriver driver, Inbox inbox, int size)
    {
        var wanted = PickerDriver.Filter(inbox, "", HistoryScope.Images).Count;
        foreach (var label in new[] { "thumbnails, first time", "thumbnails, after a restart" })
        {
            var first = new List<double>();
            var all = new List<double>();
            WaitForPreviews(inbox);
            for (var i = 0; i < 4; i++)
            {
                driver.Open();
                var search = Find<TextBox>(driver.Window)!;
                search.Text = "zzqxv";
                Press(driver.Window, Key.Tab);
                Press(driver.Window, Key.Tab);
                Settle(TimeSpan.FromSeconds(1));
                driver.ForgetThumbnails();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                if (label.EndsWith("first time", StringComparison.Ordinal))
                {
                    foreach (var file in Directory.GetFiles(Path.Combine(inbox.Directory, "files"), "*.preview.png")) File.Delete(file);
                }
                var started = Stopwatch.GetTimestamp();
                search.Text = "";
                var (screen, rest) = WaitForImages(driver.Window, wanted, started);
                if (i > 0)
                {
                    first.Add(screen);
                    all.Add(rest);
                }
                Settle(TimeSpan.FromSeconds(1));
                driver.Close();
                Idle();
            }
            Report($"{label}, first {FirstScreen}", size, first, FirstScreen);
            Report($"{label}, all", size, all, wanted);
        }
    }

    private static void WaitForPreviews(Inbox inbox)
    {
        var files = Path.Combine(inbox.Directory, "files");
        var count = -1;
        while (Directory.GetFiles(files, "*.preview.png*").Length is var now && now != count)
        {
            count = now;
            Thread.Sleep(700);
        }
    }

    private static (double First, double All) WaitForImages(Window window, int wanted, long started)
    {
        var first = 0.0;
        var all = 0.0;
        var frame = new DispatcherFrame();
        void OnFrame(object? sender, EventArgs e)
        {
            var elapsed = Stopwatch.GetElapsedTime(started);
            if (first == 0 && ImagesInView(window) >= FirstScreen) first = elapsed.TotalMilliseconds;
            if (Images(window) >= wanted) all = elapsed.TotalMilliseconds;
            if ((first > 0 && all > 0) || elapsed > TimeSpan.FromSeconds(30)) frame.Continue = false;
        }
        CompositionTarget.Rendering += OnFrame;
        Dispatcher.PushFrame(frame);
        CompositionTarget.Rendering -= OnFrame;
        return first > 0 && all > 0 ? (first, all) : throw new InvalidOperationException($"Only {Images(window)} of {wanted} thumbnails");
    }

    private static int Images(DependencyObject root) => All<Image>(root).Count(x => x.Source is not null && x.ActualWidth is > 0 and <= 70);

    private static int ImagesInView(Window window) => All<Image>(window).Count(x => x.Source is not null && x.ActualWidth is > 0 and <= 70 && x.TranslatePoint(default, window).Y is > 60 and < 350);

    private static void Press(Window window, Key key)
    {
        var source = PresentationSource.FromVisual(window)!;
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, () => { });

    private static void Settle(TimeSpan limit)
    {
        var started = Stopwatch.GetTimestamp();
        var quiet = 0;
        while (quiet < 6 && Stopwatch.GetElapsedTime(started) < limit)
        {
            var before = ThreadPool.CompletedWorkItemCount;
            Thread.Sleep(5);
            Idle();
            quiet = before == ThreadPool.CompletedWorkItemCount && ThreadPool.PendingWorkItemCount == 0 ? quiet + 1 : 0;
        }
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject => All<T>(root).FirstOrDefault();

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is T match) yield return match;
            foreach (var each in All<T>(child)) yield return each;
        }
    }

    private static void Snapshot(Window window, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        window.UpdateLayout();
        var target = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 1.5), (int)Math.Ceiling(window.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        target.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void Measure(string name, int size, int runs, Func<int> work, int warm = 3)
    {
        var matches = 0;
        for (var i = 0; i < warm; i++) matches = work();
        var times = new List<double>(runs);
        for (var i = 0; i < runs; i++)
        {
            var started = Stopwatch.GetTimestamp();
            matches = work();
            times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        Report(name, size, times, matches);
    }

    private static void Report(string name, int size, List<double> times, int matches)
    {
        times.Sort();
        var median = times[times.Count / 2];
        var high = times[Math.Min(times.Count - 1, (int)(times.Count * 0.95))];
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name}\t{size}\t{median:F4}\t{high:F4}\t{matches}"));
    }

    private static void Seed(string directory, int size, bool mixed, byte[] large, byte[] small)
    {
        var files = Path.Combine(directory, "files");
        Directory.CreateDirectory(files);
        var random = new Random(42);
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var items = new List<CaptureItem>(size);
        var pictures = 0;
        for (var i = 0; i < size; i++)
        {
            var bytes = new byte[16];
            random.NextBytes(bytes);
            var id = new Guid(bytes);
            var at = start.AddMinutes(-i);
            if (i % 5 == 4)
            {
                var name = $"{HistoryJson.IdString(id)}.png";
                if (pictures++ < MainPicture) File.WriteAllBytes(Path.Combine(files, name), pictures % 2 == 0 ? small : large);
                items.Add(new CaptureItem(id, i % 2 == 0 ? CaptureKind.Screenshot : CaptureKind.Image, at, at, 1, false, null, name, "Browser", null, i.ToString(CultureInfo.InvariantCulture)));
                continue;
            }
            var kind = i % 10 == 3 ? CaptureKind.Dictation : CaptureKind.Text;
            items.Add(new CaptureItem(id, kind, at, at, 1, false, Sentence(random, random.Next(20, 4000), mixed), null, i % 3 == 0 ? "Editor" : "Browser", null, i.ToString(CultureInfo.InvariantCulture)));
        }
        File.WriteAllText(Path.Combine(directory, "history.json"), HistoryJson.Encode(items));
    }

    private static string Sentence(Random random, int length, bool mixed)
    {
        var text = new StringBuilder(length + 16);
        if (random.Next(100) < 7) text.Append("quartz ");
        while (text.Length < length)
        {
            var foreign = mixed && random.Next(4) == 0;
            text.Append(foreign ? Foreign[random.Next(Foreign.Length)] : Words[random.Next(Words.Length)]);
            text.Append(random.Next(12) == 0 ? '\n' : ' ');
        }
        return text.ToString();
    }

    private static unsafe byte[] Picture(int width, int height)
    {
        var random = new Random(7);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var at = ((y * width) + x) * 4;
                var ink = y % 24 < 14 && (x / 7 * 31 + y / 24 * 17) % 5 < 2;
                pixels[at] = ink ? (byte)random.Next(40, 90) : (byte)(240 - (y * 40 / height));
                pixels[at + 1] = ink ? (byte)60 : (byte)(235 - (x * 30 / width));
                pixels[at + 2] = ink ? (byte)50 : (byte)230;
                pixels[at + 3] = 255;
            }
        }
        fixed (byte* pointer = pixels) return PngEncoder.EncodeBgra((nint)pointer, width, height, width * 4);
    }

    private static void Remove(string root)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Directory.Delete(root, recursive: true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(200);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
        Console.Error.WriteLine($"Could not delete {root}");
    }
}
