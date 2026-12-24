using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed class Dictation : IDisposable
{
    private const int TapMs = 250;
    private const int TailMs = 200;

    private readonly Inbox inbox;
    private readonly VocabularyStore vocabulary;
    private readonly Func<IntPtr> clipboardOwner;
    private readonly Func<NaviSettings> settings;
    private readonly Action<bool> captureEscape;
    private readonly DispatcherTimer pump = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromMinutes(15) };
    private readonly List<float> audio = [];
    private Transcriber? transcriber;
    private Task? loading;
    private CancellationTokenSource? waitBeforeLoad;
    private AudioCapture? mic;
    private DictationPill? pill;
    private IntPtr target;
    private long pressedAt;
    private bool locked;
    private int generation;
    private Task? live;
    private int liveAt;

    public Dictation(Inbox inbox, VocabularyStore vocabulary, Func<IntPtr> clipboardOwner, Func<NaviSettings> settings, Action<bool> captureEscape)
    {
        this.inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        this.vocabulary = vocabulary ?? throw new ArgumentNullException(nameof(vocabulary));
        this.clipboardOwner = clipboardOwner ?? throw new ArgumentNullException(nameof(clipboardOwner));
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        this.captureEscape = captureEscape ?? throw new ArgumentNullException(nameof(captureEscape));
        pump.Tick += (_, _) => Pump();
        idle.Tick += (_, _) => Unload();
    }

    public bool Listening => mic is not null;

    public void Prepare(bool download = true, int delayMs = 0)
    {
        if (transcriber is not null) return;
        if (loading is { IsCompleted: false })
        {
            if (delayMs == 0) waitBeforeLoad?.Cancel();
            return;
        }
        if (!download && !SpeechModel.Ready) return;
        waitBeforeLoad?.Dispose();
        var wait = waitBeforeLoad = new CancellationTokenSource();
        var fetching = !SpeechModel.Ready;
        if (fetching) Toast.Show("Downloading the speech model (650 MB)…", Forms.Cursor.Position);
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        loading = Task.Run(async () =>
        {
            if (delayMs > 0)
            {
                try
                {
                    await Task.Delay(delayMs, wait.Token).ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                }
            }
            if (!await SpeechModel.EnsureAsync(null, CancellationToken.None).ConfigureAwait(false))
            {
                if (fetching) _ = dispatcher.BeginInvoke(() => Toast.Show("Could not download the speech model", Forms.Cursor.Position));
                return;
            }
            if (fetching) _ = dispatcher.BeginInvoke(() => Toast.Show("Talk to Type is ready", Forms.Cursor.Position));
            var started = Timing.Now;
            var priority = Thread.CurrentThread.Priority;
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            Transcriber? made;
            try
            {
                made = Transcriber.Load();
            }
            finally
            {
                Thread.CurrentThread.Priority = priority;
            }
            Timing.Log("speech → model loaded", started);
            transcriber = made;
            _ = dispatcher.BeginInvoke(() => idle.Start());
        });
    }

    public void KeyChanged(bool down)
    {
        if (down)
        {
            if (Listening)
            {
                if (locked) Finish();
                return;
            }
            Start();
            return;
        }
        if (!Listening || locked) return;
        var held = System.Diagnostics.Stopwatch.GetElapsedTime(pressedAt).TotalMilliseconds;
        if (held < TapMs)
        {
            if (settings().TapToStartAndStop)
            {
                locked = true;
                pill?.ShowLocked();
                return;
            }
            Cancel();
            return;
        }
        Finish();
    }

    public async Task PasteLast()
    {
        var last = inbox.Items.Where(i => i.Kind == CaptureKind.Dictation && i.Text is not null).OrderByDescending(i => i.CreatedAt).FirstOrDefault();
        if (last?.Text is null)
        {
            Toast.Show("No dictation yet", Forms.Cursor.Position);
            return;
        }
        target = Native.ForegroundWindow();
        await Type(last.Text).ConfigureAwait(true);
    }

    public void Cancel()
    {
        if (!Listening) return;
        generation++;
        StopMic();
        pill?.Hide();
    }

    public void Dispose()
    {
        StopMic();
        waitBeforeLoad?.Dispose();
        pill?.Close();
        transcriber?.Dispose();
    }

    private void Start()
    {
        idle.Stop();
        target = Native.ForegroundWindow();
        pressedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        locked = false;
        audio.Clear();
        liveAt = 0;
        AudioCapture.EnsureCom();
        mic = AudioCapture.TryStart(loopback: false);
        if (mic is null)
        {
            Toast.Show("No microphone", Forms.Cursor.Position);
            return;
        }
        captureEscape(true);
        pill ??= new DictationPill();
        pill.ShowListening(Forms.Cursor.Position, settings().ShowWordsWhileTalking);
        pump.Start();
        Prepare();
        if (vocabulary.Current.Terms.Count > 0) ThreadPool.QueueUserWorkItem(_ => vocabulary.Words.Warm());
    }

    private void Unload()
    {
        idle.Stop();
        if (Listening || loading is { IsCompleted: false }) return;
        var old = transcriber;
        transcriber = null;
        old?.Dispose();
        ErrorLog.Write("Speech model unloaded after 15 idle minutes");
    }

    private void Pump()
    {
        if (mic is null) return;
        var before = audio.Count;
        mic.Drain(audio);
        FeedTestAudio(before);
        if (audio.Count > before) pill?.SetLevel(DictationText.Level(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(audio)[before..]));
        LiveWords();
    }

    private void LiveWords()
    {
        if (!settings().ShowWordsWhileTalking || transcriber is not { } model || live is { IsCompleted: false }) return;
        var frames = audio.Count / 2;
        if (frames - liveAt < AudioCapture.SampleRate * 4 / 10) return;
        liveAt = frames;
        var window = Math.Min(audio.Count, AudioCapture.SampleRate * 2 * 10);
        var chunk = DictationText.ToMono16k(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(audio)[^window..]);
        if (DictationText.Loudest(chunk) < 0.25f) return;
        var mine = generation;
        live = Task.Run(() => model.Transcribe(chunk)).ContinueWith(task =>
        {
            if (mine != generation || !Listening || task.IsFaulted) return;
            var words = LiveText(task.Result);
            if (words.Length > 0) pill?.SetWords(words);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private string LiveText(string raw)
    {
        var text = DictationText.Clean(raw);
        return settings().WriteNumbersAsDigits ? SpokenNumbers.Digits(text, vocabulary.ProtectedTerms) : text;
    }

    private void StopMic()
    {
        pump.Stop();
        mic?.Drain(audio);
        mic?.Dispose();
        mic = null;
        captureEscape(false);
    }

    private async void Finish()
    {
        var mine = ++generation;
        pill?.ShowThinking();
        await Task.Delay(TailMs).ConfigureAwait(true);
        if (mine != generation) return;
        StopMic();
        var samples = TestAudio() ?? DictationText.ToMono16k(audio.ToArray());
        if (samples.Length < 16000 / 5 || DictationText.Loudest(samples) < 0.25f)
        {
            pill?.Hide();
            return;
        }
        if (!SpeechModel.Ready)
        {
            pill?.Hide();
            return;
        }
        if (loading is { } load) await load.ConfigureAwait(true);
        if (transcriber is null)
        {
            pill?.Hide();
            Toast.Show("Speech is not ready yet", Forms.Cursor.Position);
            Prepare();
            return;
        }
        var started = Timing.Now;
        string raw;
        try
        {
            raw = await Task.Run(() => Spell(transcriber.Transcribe(samples))).ConfigureAwait(true);
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
            pill?.Hide();
            Toast.Show("Could not turn that into text", Forms.Cursor.Position);
            return;
        }
        Timing.Log("dictation → text", started);
        idle.Start();
        pill?.Hide();
        if (mine != generation) return;
        var options = settings();
        var text = DictationFormatter.Format(DictationText.Clean(raw), new DictationFormatting { Numbers = options.WriteNumbersAsDigits, Lists = options.FormatSpokenLists, Punctuation = options.SpokenPunctuation, ProtectedTerms = vocabulary.ProtectedTerms });
        if (text.Length == 0) return;
        inbox.AddText(text, CaptureKind.Dictation, "Navi Dictation");
        await Type(text).ConfigureAwait(true);
    }

    private string Spell(string heard)
    {
        var started = Timing.Now;
        var text = vocabulary.Correct(heard, out var swaps);
        Timing.Log($"dictation → vocabulary, {swaps.Count} fixed", started);
        return text;
    }

    [System.Diagnostics.Conditional("NAVI_DEV")]
    private void FeedTestAudio(int before)
    {
        if (TestAudio() is not { } wav) return;
        audio.RemoveRange(before, audio.Count - before);
        var due = (int)(System.Diagnostics.Stopwatch.GetElapsedTime(pressedAt).TotalSeconds * 16000);
        var have = audio.Count / 6;
        for (var i = have; i < Math.Min(due, wav.Length); i++)
        {
            for (var k = 0; k < 6; k++) audio.Add(wav[i]);
        }
    }

    private static float[]? TestAudio()
    {
#if NAVI_DEV
        var wav = Environment.GetEnvironmentVariable("NAVI_DICTATION_WAV");
        if (string.IsNullOrEmpty(wav) || !System.IO.File.Exists(wav)) return null;
        var bytes = System.IO.File.ReadAllBytes(wav);
        var samples = new float[(bytes.Length - 44) / 2];
        for (var i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(bytes, 44 + (i * 2)) / 32768f;
        return samples;
#else
        return null;
#endif
    }

    private async Task Type(string text)
    {
        var previous = ClipboardSnapshot.Take(clipboardOwner());
        ClipboardShot.SetText(clipboardOwner(), PasteText.For(target, text));
        if (target != IntPtr.Zero) Native.BringToFront(target);
        await Task.Delay(40).ConfigureAwait(true);
        for (var i = 0; i < 50 && (Native.IsDown(Native.VkMenu) || Native.IsDown(Native.VkShift) || Native.IsDown(Native.VkLWin) || Native.IsDown(Native.VkRWin)); i++) await Task.Delay(20).ConfigureAwait(true);
        Native.SendPaste();
        await Task.Delay(1000).ConfigureAwait(true);
        previous?.Restore(clipboardOwner());
    }
}

public sealed class DictationPill : Window
{
    private const int Bars = 22;
    private const int WordsLimit = 34;
    private readonly List<Border> bars = [];
    private readonly TextBlock label = new() { Foreground = NaviTheme.Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock words = new() { Foreground = Brushes.White, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 7, 12, 0), TextTrimming = TextTrimming.None };
    private readonly Border body;
    private readonly Random wobble = new();
    private System.Drawing.Point near;

    public DictationPill()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = -10000;
        Top = -10000;
        Title = "Navi Pill";
        FontFamily = NaviTheme.Font;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Height = 34 };
        for (var i = 0; i < Bars; i++)
        {
            var bar = new Border { Width = 3, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Brushes.White, Margin = new Thickness(1.5, 0, 1.5, 0), VerticalAlignment = VerticalAlignment.Center };
            bars.Add(bar);
            row.Children.Add(bar);
        }
        row.Children.Add(label);
        body = new Border
        {
            Width = 240,
            Margin = new Thickness(12),
            CornerRadius = new CornerRadius(17),
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x11, 0x11, 0x14)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { words, row } },
        };
        Content = body;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(handle, -20, Native.GetWindowLong(handle, -20) | 0x20 | 0x80 | 0x08000000);
            Native.HideFromCapture(handle);
        };
        ContentRendered += (_, _) => Place();
        SizeChanged += (_, _) => Place();
    }

    public void ShowListening(System.Drawing.Point at, bool showWords)
    {
        near = at;
        label.Text = "";
        words.Text = "Listening…";
        words.Foreground = NaviTheme.Dim;
        words.Visibility = showWords ? Visibility.Visible : Visibility.Collapsed;
        body.CornerRadius = new CornerRadius(showWords ? 14 : 17);
        foreach (var bar in bars)
        {
            bar.BeginAnimation(OpacityProperty, null);
            bar.Opacity = 1;
            bar.Height = 3;
        }
        if (!IsVisible) Show();
        else Place();
    }

    public void ShowLocked() => label.Text = "Locked";

    public void SetWords(string text)
    {
        words.Foreground = Brushes.White;
        words.Text = text.Length > WordsLimit ? "…" + text[^WordsLimit..].TrimStart() : text;
    }

    public void SetLevel(float level)
    {
        for (var i = 0; i < bars.Count; i++)
        {
            var center = 1 - (Math.Abs(i - ((bars.Count - 1) / 2.0)) / bars.Count);
            bars[i].Height = 3 + (level * 18 * center * (0.6 + (wobble.NextDouble() * 0.4)));
        }
    }

    public void ShowThinking()
    {
        for (var i = 0; i < bars.Count; i++)
        {
            bars[i].Height = 3;
            var shimmer = new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(500)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(i * 40) };
            bars[i].BeginAnimation(OpacityProperty, shimmer);
        }
    }

    private void Place()
    {
        if (!IsVisible) return;
        var handle = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)(ActualWidth * dpi.DpiScaleX);
        var height = (int)(ActualHeight * dpi.DpiScaleY);
        var area = Forms.Screen.FromPoint(near).WorkingArea;
        Native.MoveWindow(handle, area.Left + ((area.Width - width) / 2), area.Bottom - height - (int)(16 * dpi.DpiScaleY));
    }
}
