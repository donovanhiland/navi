
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed class NaviApp : IDisposable
{
    private static readonly HashSet<MenuCommand> Built =
        [MenuCommand.AllInOne, MenuCommand.CaptureArea, MenuCommand.CaptureFullscreen, MenuCommand.CaptureText, MenuCommand.ScrollingCapture, MenuCommand.SelfTimer, MenuCommand.Timer3, MenuCommand.Timer5, MenuCommand.Timer10, MenuCommand.RecordScreen, MenuCommand.StopRecording, MenuCommand.CloseAllCards, MenuCommand.UnlockPinnedShots, MenuCommand.ClosePinnedShots, MenuCommand.OpenHistory, MenuCommand.Settings, MenuCommand.Quit];

    private static readonly HashSet<NaviAction> BuiltKeys =
        [NaviAction.AllInOne, NaviAction.PickColor, NaviAction.PasteLastDictation, NaviAction.CaptureArea, NaviAction.CaptureFullscreen, NaviAction.CaptureText, NaviAction.ScrollingCapture, NaviAction.Record, NaviAction.OpenHistory, NaviAction.MenuAtMouse];

    private static readonly TimeSpan MenuFade = TimeSpan.FromMilliseconds(150);

    private readonly Application application;
    private readonly SettingsStore settings;
    private readonly Inbox inbox;
    private readonly Updater updater;
    private readonly Telemetry telemetry;
    private readonly VocabularyStore vocabulary;
    private readonly WordWatcher wordWatcher;
    private TrayIcon? tray;
    private HotKeys? hotKeys;
    private KeyboardHook? keyboardHook;
    private NaviPopup? open;
    private SettingsWindow? settingsWindow;
    private UsageWindow? usageWindow;
    private UsagePrompt? usagePrompt;
    private AreaOverlay? overlay;
    private (Frame Frozen, Frame Dim, PixelRect Screen)? area;
    private CornerCards? cards;
    private ClipboardWatcher? clipboard;
    private PinBoard? pins;
    private Dictation? dictation;
    private IntPtr areaReturnTo;
    private bool pickingForRecording;
    private bool pickingForText;
    private bool pickingForScroll;
    private ScrollCapture? scrolling;
    private AllInOneBar? aioBar;
    private int selfTimer;
    private ScreenRecorder? recorder;
    private ScreenRecorder? prepared;
    private RecordBar? recordBar;
    private RecordFrame? recordFrame;
    private PixelRect recordArea;
    private IntPtr recordReturnTo;
    private static readonly TimeSpan PasteDelay = TimeSpan.FromMilliseconds(60);
    private readonly HistoryThumbnails thumbnails;
    private bool historyWarmupQueued;
    private HistoryPicker? picker;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CornerCard, string> savedFiles = [];

    public NaviApp(Application application)
    {
        this.application = application ?? throw new ArgumentNullException(nameof(application));
        var directory = NaviPaths.DataDirectory(Program.IsDev);
        settings = new SettingsStore(directory);
        inbox = new Inbox(directory);
        thumbnails = new HistoryThumbnails(inbox);
        updater = new Updater(application.Shutdown);
        telemetry = new Telemetry(settings, inbox, directory);
        application.SessionEnding += (_, _) => inbox.Flush();
        application.Exit += (_, _) => inbox.Flush();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => inbox.Flush();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => inbox.Flush();
        vocabulary = new VocabularyStore(directory, new WindowsWordList());
        wordWatcher = new WordWatcher(vocabulary, inbox, settings);
    }

    public void Start()
    {
        tray = new TrayIcon(NaviPaths.AppName(Program.IsDev));
        tray.Clicked += (_, at) =>
        {
            if (recorder is not null) _ = StopRecording();
            else Toggle(() => ShowMenu(at));
        };
        clipboard = new ClipboardWatcher(inbox);
        hotKeys = new HotKeys();
        hotKeys.Pressed += (_, action) => OnHotKey(action);
        keyboardHook = new KeyboardHook(application.Dispatcher);
        keyboardHook.Pressed += (_, action) => OnHotKey(action);
        dictation = new Dictation(inbox, vocabulary, () => clipboard?.Handle ?? IntPtr.Zero, () => settings.Current, on => { if (keyboardHook is not null) keyboardHook.CaptureEscape = on; });
        keyboardHook.TalkKey += (_, down) => dictation.KeyChanged(down);
        keyboardHook.Escape += (_, _) => dictation.Cancel();
        overlay = new AreaOverlay();
        overlay.Selected += (_, rect) => OnAreaSelected(rect);
        overlay.Cancelled += (_, _) => OnAreaCancelled();
        overlay.ColorPicked += (_, color) => OnColorPicked(color);
        cards = new CornerCards(new CardActions { Copy = CopyCard, Save = card => SaveCard(card, close: true), ShowInExplorer = ShowCardInExplorer, Pin = PinCard, CopyText = card => _ = CopyCardText(card), Annotate = card => _ = AnnotateCard(card), Background = card => _ = BackdropCard(card) });
        pins = new PinBoard(png => { if (hotKeys is not null) ClipboardShot.FromPng(png).Set(hotKeys.Handle); });
        application.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => cards?.Warm());
        application.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, WarmHistory);
        inbox.Changed += (_, _) => QueueHistoryWarmup();
        ScreenGrabber.Warm();
        ThreadPool.QueueUserWorkItem(_ => MediaWriter.Warm());
        RecordSelfTest();
        SpeechSelfTest();
        ThreadPool.QueueUserWorkItem(_ => WindowList.Prefetch(WindowList.TopToBottom(ScreenCapture.VirtualScreen)));
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        RegisterHotKeys();
        StartupRegistration.Apply(settings.Current.StartWithWindows);
        settings.Changed += OnSettingsChanged;
        updater.Start();
        telemetry.Start();
        wordWatcher.Start();
        if (!settings.Current.AskedAboutUsage) application.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, AskAboutUsage);
        using (var self = System.Diagnostics.Process.GetCurrentProcess()) Timing.LogMilliseconds("launch → ready", (DateTime.Now - self.StartTime).TotalMilliseconds);
    }

    public void Dispose()
    {
        settings.Changed -= OnSettingsChanged;
        if (recorder is not null)
        {
            try
            {
                recorder.Stop().Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException error)
            {
                ErrorLog.Write(error);
            }
        }
        prepared?.Cancel();
        recordBar?.Close();
        recordFrame?.Close();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        ScreenGrabber.Reset();
        updater.Dispose();
        telemetry.Dispose();
        wordWatcher.Dispose();
        usagePrompt?.Close();
        usageWindow?.Close();
        open?.Close();
        settingsWindow?.Close();
        overlay?.Dispose();
        pins?.CloseAll();
        cards?.CloseAll();
        OnAreaCancelled();
        dictation?.Dispose();
        keyboardHook?.Dispose();
        picker?.Close();
        clipboard?.Dispose();
        hotKeys?.Dispose();
        tray?.Dispose();
        inbox.Flush();
    }

    private static void OnDisplaysChanged(object? sender, EventArgs e) => ScreenGrabber.Reset();

    private void OnSettingsChanged(object? sender, NaviSettings next)
    {
        StartupRegistration.Apply(next.StartWithWindows);
        RegisterHotKeys();
    }

    private void RegisterHotKeys()
    {
        if (hotKeys is null || keyboardHook is null) return;
        hotKeys.UnregisterAll();
        var plan = HotKeyPlan.For(settings.Current, BuiltKeys);
        foreach (var key in plan.Where(k => k.Route == KeyRoute.HotKey && (k.Action != NaviAction.PasteLastDictation || settings.Current.TalkToType))) hotKeys.Register(key.Action, key.Shortcut);
        keyboardHook.Set(plan.Where(k => k.Route == KeyRoute.Hook).Select(k => (k.Action, k.Shortcut)));
        var talk = settings.Current;
        keyboardHook.SetTalkKey(talk.TalkToType ? (talk.TalkKey == TalkKey.RightAlt ? 0xA5u : 0xA3u) : 0u);
        if (talk.TalkToType) dictation?.Prepare(download: false, delayMs: 20_000);
    }

    private void OnHotKey(NaviAction action)
    {
        switch (action)
        {
            case NaviAction.MenuAtMouse:
                Toggle(() => ShowMenu(Forms.Cursor.Position));
                break;
            case NaviAction.CaptureArea:
                open?.CloseAll();
                CaptureArea();
                break;
            case NaviAction.CaptureFullscreen:
                open?.CloseAll();
                CaptureFullscreen();
                break;
            case NaviAction.AllInOne:
                open?.CloseAll();
                CaptureAllInOne();
                break;
            case NaviAction.PasteLastDictation:
                if (dictation is not null) _ = dictation.PasteLast();
                break;
            case NaviAction.PickColor:
                open?.CloseAll();
                CaptureArea(forColor: true);
                break;
            case NaviAction.ScrollingCapture:
                open?.CloseAll();
                CaptureArea(forScroll: true);
                break;
            case NaviAction.CaptureText:
                open?.CloseAll();
                CaptureArea(forText: true);
                break;
            case NaviAction.Record:
                open?.CloseAll();
                ToggleRecording();
                break;
            case NaviAction.OpenHistory:
                open?.CloseAll();
                ToggleHistory();
                break;
            default:
                break;
        }
    }

    private void CaptureArea(bool forRecording = false, int timer = 0, bool forText = false, bool forColor = false, bool forScroll = false)
    {
        if (overlay is null || overlay.Active || scrolling is not null) return;
        pickingForScroll = forScroll;
        pickingForRecording = forRecording;
        pickingForText = forText;
        selfTimer = timer;
        var started = PressedAt();
        areaReturnTo = Native.ForegroundWindow();
        var screen = ScreenCapture.VirtualScreen;
        var frozen = DesktopIcons.WhileHidden(settings.Current.HideDesktopIcons, fresh => Frame.Grab(screen, fresh));
        Timing.Log("select → frozen", started);
        var dim = frozen.Dimmed(forColor ? 256 : AreaOverlay.DimKeep);
        Timing.Log("select → dimmed", started);
        IReadOnlyList<OnScreenWindow> windows = forText || forColor || forScroll ? [] : WindowList.TopToBottom(screen);
        WindowList.Prefetch(windows);
        Timing.Log("select → windows", started);
        area = (frozen, dim, screen);
        overlay.Begin(frozen, dim, screen, windows, started, forColor);
    }

    private void OnAreaSelected(PixelRect rect)
    {
        if (aioBar is not null) selfTimer = aioBar.Timer;
        CloseAllInOne();
        var back = areaReturnTo;
        ReturnFocus();
        if (area is not { } current) return;
        var (frozen, dim, origin) = current;
        area = null;
        dim.Dispose();
        var onScreen = new PixelRect(rect.X + origin.X, rect.Y + origin.Y, rect.Width, rect.Height);
        if (pickingForRecording)
        {
            frozen.Dispose();
            ShowRecordBar(onScreen, back);
            return;
        }
        if (selfTimer > 0)
        {
            frozen.Dispose();
            _ = TimedShot(onScreen, selfTimer);
            return;
        }
        if (pickingForText)
        {
            _ = CopyTextFrom(frozen, rect, onScreen);
            return;
        }
        if (pickingForScroll)
        {
            frozen.Dispose();
            StartScrolling(onScreen);
            return;
        }
        if (overlay?.PickedWindow is { } picked && WindowShot.TryGrab(picked.Handle, onScreen) is { } windowShot)
        {
            frozen.Dispose();
            _ = KeepAsync(windowShot, new PixelRect(0, 0, onScreen.Width, onScreen.Height), ScreenCapture.DisplayOf(onScreen), Timing.Now, "window");
            return;
        }
        _ = KeepAsync(frozen, rect, ScreenCapture.DisplayOf(onScreen), Timing.Now, "shot");
    }

    private void OnColorPicked(System.Drawing.Color color)
    {
        var near = Forms.Cursor.Position;
        OnAreaCancelled();
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        if (clipboard is not null) ClipboardShot.SetText(clipboard.Handle, hex);
        inbox.AddText(hex, CaptureKind.Text, "Navi Color");
        Toast.Show($"Copied {hex}", near, System.Windows.Media.Color.FromRgb(color.R, color.G, color.B));
    }

    private void OnAreaCancelled()
    {
        CloseAllInOne();
        ReturnFocus();
        if (area is not { } current) return;
        var (frozen, dim, _) = current;
        area = null;
        dim.Dispose();
        frozen.Dispose();
    }

    [System.Diagnostics.Conditional("NAVI_DEV")]
    private static void SpeechSelfTest()
    {
        var wav = Environment.GetEnvironmentVariable("NAVI_SPEECH_SELFTEST");
        if (string.IsNullOrEmpty(wav)) return;
        _ = Task.Run(() =>
        {
            var load = Timing.Now;
            using var transcriber = Transcriber.Load();
            Timing.Log("speech → model loaded", load);
            if (transcriber is null) return;
            var bytes = File.ReadAllBytes(wav);
            var samples = new float[(bytes.Length - 44) / 2];
            for (var i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(bytes, 44 + (i * 2)) / 32768f;
            var run = Timing.Now;
            var text = transcriber.Transcribe(samples);
            Timing.Log("speech → transcribed", run);
            ErrorLog.Write($"SPEECH \"{text}\" -> \"{DictationFormatter.Format(DictationText.Clean(text), DictationFormatting.All)}\" ({samples.Length / 16000.0:F1} s of audio)");
        });
    }

    [System.Diagnostics.Conditional("NAVI_DEV")]
    private static void RecordSelfTest()
    {
        if (Environment.GetEnvironmentVariable("NAVI_RECORD_SELFTEST") != "1") return;
        var path = Path.Combine(Path.GetTempPath(), "navi-selftest.mp4");
        var recorder = ScreenRecorder.Prepare(ScreenCapture.DisplayUnderMouse, path);
        _ = Task.Delay(9000).ContinueWith(async _ =>
        {
            try
            {
                recorder.Go();
                await Task.Delay(3000).ConfigureAwait(false);
                var result = await recorder.Stop().ConfigureAwait(false);
                ErrorLog.Write($"SELFTEST recorded {result.Duration} to {result.Path}, {new FileInfo(result.Path).Length} bytes, {result.Area}");
            }
#pragma warning disable CA1031
            catch (Exception error)
#pragma warning restore CA1031
            {
                ErrorLog.Write($"SELFTEST failed: {error.Message}");
            }
        }, TaskScheduler.Default);
    }

    private void ToggleRecording()
    {
        if (recorder is not null)
        {
            _ = StopRecording();
            return;
        }
        if (recordBar is not null)
        {
            CloseRecordSetup();
            return;
        }
        CaptureArea(forRecording: true);
    }

    private void ShowRecordBar(PixelRect area, IntPtr back)
    {
        recordArea = area;
        recordReturnTo = back;
        var display = ScreenCapture.DisplayOf(area);
        prepared = PrepareRecorder(area);
        recordFrame = new RecordFrame(area);
        recordFrame.Show();
        var bar = new RecordBar(area, display, settings.Current.RecordMicrophone);
        bar.MicrophoneToggled += (_, _) =>
        {
            settings.Update(s => s with { RecordMicrophone = bar.Microphone });
            prepared?.Cancel();
            prepared = PrepareRecorder(recordArea);
        };
        bar.Record += (_, _) => BeginRecording();
        bar.Cancel += (_, _) => CloseRecordSetup();
        bar.Stop += (_, _) => _ = StopRecording();
        bar.Fullscreen += (_, _) =>
        {
            recordArea = display;
            prepared?.Cancel();
            prepared = PrepareRecorder(display);
            recordFrame?.Move(display);
            bar.SetArea(display);
        };
        recordBar = bar;
        bar.Show();
    }

    private void CloseRecordSetup()
    {
        prepared?.Cancel();
        prepared = null;
        recordBar?.Close();
        recordFrame?.Close();
        recordBar = null;
        recordFrame = null;
        if (recordReturnTo != IntPtr.Zero) Native.BringToFront(recordReturnTo);
        recordReturnTo = IntPtr.Zero;
    }

    private void BeginRecording()
    {
        if (recorder is not null || recordBar is null) return;
        var started = recorder = prepared ?? PrepareRecorder(recordArea);
        prepared = null;
        started.Go();
        recordBar.ShowRecording(() => started.Elapsed);
        recordFrame?.ShowRecording();
        tray?.SetRecording(true);
        if (recordReturnTo != IntPtr.Zero) Native.BringToFront(recordReturnTo);
    }

    private ScreenRecorder PrepareRecorder(PixelRect area) =>
        ScreenRecorder.Prepare(area, NewRecordingPath(), settings.Current.RecordComputerAudio, settings.Current.RecordMicrophone, settings.Current.RecordShowClicks);

    private static string NewRecordingPath()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Navi");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, $"{Guid.NewGuid():N}.mp4");
    }

    private async Task StopRecording()
    {
        var current = recorder;
        if (current is null) return;
        recorder = null;
        recordBar?.Close();
        recordFrame?.Close();
        recordBar = null;
        recordFrame = null;
        tray?.SetRecording(false);
        try
        {
            Recording result;
            try
            {
                result = await current.Stop().ConfigureAwait(true);
            }
            catch (TaskCanceledException)
            {
                Toast.Show("The recording stopped before it started", Forms.Cursor.Position);
                return;
            }
            var item = inbox.MoveFileIn(result.Path, "mp4", CaptureKind.Recording);
            var thumb = result.Thumbnail;
            var thumbnail = System.Windows.Media.Imaging.BitmapSource.Create(thumb.Width, thumb.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, thumb.Pixels, thumb.Width * 4);
            thumbnail.Freeze();
            if (item is not null) thumbnails.Remember(item.Id, thumbnail);
            var video = item is null ? result.Path : inbox.FilePath(item);
            cards?.Show(new CardShot(Task.FromResult(Array.Empty<byte>()), thumbnail, DateTimeOffset.Now, ScreenCapture.DisplayOf(result.Area), video, result.Duration) { InboxId = item?.Id });
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
        }
    }

    private async Task CopyTextFrom(Frame frame, PixelRect rect, PixelRect onScreen)
    {
        try
        {
            var max = (int)TextRecognizer.MaxDimension;
            var pixels = await Task.Run(() => frame.Thumbnail(rect, max, max)).ConfigureAwait(true);
            await CopyText(pixels.Pixels, pixels.Width, pixels.Height, new System.Drawing.Point(onScreen.X + (onScreen.Width / 2), onScreen.Y + (onScreen.Height / 2))).ConfigureAwait(true);
        }
        finally
        {
            frame.Dispose();
        }
    }

    private async Task CopyText(byte[] bgra, int width, int height, System.Drawing.Point near)
    {
        string text;
        try
        {
            text = await TextRecognizer.Recognize(bgra, width, height).ConfigureAwait(true);
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
            text = "";
        }
        if (text.Length == 0)
        {
            Toast.Show("No text found", near);
            return;
        }
        if (clipboard is not null) ClipboardShot.SetText(clipboard.Handle, text);
        inbox.AddText(text, CaptureKind.Text, "Navi OCR");
        var preview = text.Replace('\n', ' ');
        Toast.Show($"Copied: {(preview.Length > 60 ? preview[..60] + "…" : preview)}", near);
    }

    private async Task CopyCardText(CornerCard card)
    {
        if (card.Shot.VideoPath is not null) return;
        var png = await card.Shot.Png.ConfigureAwait(true);
        var (pixels, width, height) = DecodeBgra(png);
        var display = card.Shot.Display;
        await CopyText(pixels, width, height, new System.Drawing.Point(display.X + (display.Width / 2), display.Y + (display.Height / 2))).ConfigureAwait(true);
    }

    private static (byte[] Pixels, int Width, int Height) DecodeBgra(byte[] png)
    {
        using var stream = new MemoryStream(png);
        var decoder = new System.Windows.Media.Imaging.PngBitmapDecoder(stream, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        var source = new System.Windows.Media.Imaging.FormatConvertedBitmap(decoder.Frames[0], System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var pixels = new byte[source.PixelWidth * source.PixelHeight * 4];
        source.CopyPixels(pixels, source.PixelWidth * 4, 0);
        return (pixels, source.PixelWidth, source.PixelHeight);
    }

    private async Task TimedShot(PixelRect area, int seconds)
    {
        var display = ScreenCapture.DisplayOf(area);
        await Countdown.Run(seconds, display).ConfigureAwait(true);
        var frame = DesktopIcons.WhileHidden(settings.Current.HideDesktopIcons, fresh => Frame.Grab(area, fresh));
        await KeepAsync(frame, new PixelRect(0, 0, area.Width, area.Height), display, Timing.Now, "timer").ConfigureAwait(true);
    }

    private void CaptureAllInOne()
    {
        if (overlay is null || overlay.Active) return;
        CaptureArea();
        if (!overlay.Active) return;
        var bar = new AllInOneBar(ScreenCapture.DisplayUnderMouse);
        bar.ModeChanged += (_, mode) =>
        {
            pickingForText = mode == AllInOneMode.Text;
            pickingForRecording = mode == AllInOneMode.Record;
            pickingForScroll = mode == AllInOneMode.Scroll;
            overlay.SetPickWindows(mode is not (AllInOneMode.Text or AllInOneMode.Scroll));
            overlay.SetWindowMode(mode == AllInOneMode.Window);
        };
        bar.Fullscreen += (_, _) =>
        {
            var timer = bar.Timer;
            overlay.Cancel();
            _ = TimedFullscreen(timer);
        };
        bar.Cancel += (_, _) => overlay.Cancel();
        bar.PickColor += (_, _) =>
        {
            overlay.Cancel();
            CaptureArea(forColor: true);
        };
        aioBar = bar;
        bar.Show();
    }

    private void CloseAllInOne()
    {
        aioBar?.Close();
        aioBar = null;
    }

    private async Task TimedFullscreen(int seconds)
    {
        var display = ScreenCapture.DisplayUnderMouse;
        if (seconds > 0) await Countdown.Run(seconds, display).ConfigureAwait(true);
        else await Task.Delay(120).ConfigureAwait(true);
        var frame = DesktopIcons.WhileHidden(settings.Current.HideDesktopIcons, fresh => Frame.Grab(display, fresh));
        await KeepAsync(frame, new PixelRect(0, 0, display.Width, display.Height), display, Timing.Now, "fullscreen").ConfigureAwait(true);
    }

    private void StartScrolling(PixelRect area)
    {
        var display = ScreenCapture.DisplayOf(area);
        var session = new ScrollCapture(area, (bgra, width, height) =>
        {
            var frame = Frame.Blank(width, height);
            Marshal.Copy(bgra, 0, frame.Bits, bgra.Length);
            _ = KeepAsync(frame, new PixelRect(0, 0, width, height), display, Timing.Now, "scroll");
        });
        session.Ended += (_, _) => { if (scrolling == session) scrolling = null; };
        scrolling = session;
        session.Start();
    }

    private void ReturnFocus()
    {
        var target = areaReturnTo;
        areaReturnTo = IntPtr.Zero;
        if (target != IntPtr.Zero) Native.BringToFront(target);
    }

    private void CaptureFullscreen()
    {
        if (overlay is null || overlay.Active) return;
        var started = PressedAt();
        var display = ScreenCapture.DisplayUnderMouse;
        var frame = DesktopIcons.WhileHidden(settings.Current.HideDesktopIcons, fresh => Frame.Grab(display, fresh));
        Timing.Log("fullscreen → grabbed", started);
        _ = KeepAsync(frame, new PixelRect(0, 0, display.Width, display.Height), display, started, "fullscreen");
    }

    private static long PressedAt()
    {
        var at = KeyboardHook.LastPressedAt;
        var now = Timing.Now;
        return at != 0 && now - at < System.Diagnostics.Stopwatch.Frequency ? at : now;
    }

    private async Task KeepAsync(Frame frame, PixelRect rect, PixelRect display, long started, string label)
    {
        Task<byte[]>? encoding = null;
        try
        {
            var copy = settings.Current.CopyToClipboard;
            var thumbTask = Task.Run(() => frame.Thumbnail(rect, (int)(CornerCards.Width * 3), (int)(CornerCards.Height * 3)));
            var clipTask = Task.Run(() => copy ? ClipboardShot.Prepare(frame, rect) : null);
            await Task.WhenAll(thumbTask, clipTask).ConfigureAwait(true);
            var thumb = thumbTask.Result;
            var clip = clipTask.Result;
            encoding = Task.Run(() => frame.Png(rect));
            var thumbnail = System.Windows.Media.Imaging.BitmapSource.Create(thumb.Width, thumb.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, thumb.Pixels, thumb.Width * 4);
            thumbnail.Freeze();
            var shot = new CardShot(encoding, thumbnail, DateTimeOffset.Now, display);
            var card = cards?.Show(shot);
            Timing.Log($"{label} → card", started);
            if (clip is not null && hotKeys is not null)
            {
                clip.Set(hotKeys.Handle);
                Timing.Log($"{label} → clipboard", started);
            }
            var png = await encoding.ConfigureAwait(true);
            Timing.Log($"{label} → png", started);
            if (clip is not null && hotKeys is not null) ClipboardShot.AddPng(hotKeys.Handle, clip.Sequence, png);
            shot.InboxId = inbox.AddFile(png, "png", CaptureKind.Screenshot, deduplicate: false)?.Id;
            if (shot.InboxId is { } id) thumbnails.Remember(id, thumbnail);
            if (card is not null && label == "shot" && settings.Current.EditAfterCapture) _ = AnnotateCard(card);
            Timing.Log($"{label} → saved", started);
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
        }
        finally
        {
            if (encoding is null || encoding.IsCompleted) frame.Dispose();
            else _ = encoding.ContinueWith(_ => frame.Dispose(), TaskScheduler.Default);
        }
    }

    private void QueueHistoryWarmup()
    {
        if (historyWarmupQueued) return;
        historyWarmupQueued = true;
        application.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            historyWarmupQueued = false;
            WarmHistory();
        });
    }

    private void WarmHistory()
    {
        var items = inbox.Items;
        ThreadPool.QueueUserWorkItem(_ => HistorySearch.Warm(items));
        thumbnails.Prefetch(items);
        if (picker is not null) return;
        picker = new HistoryPicker(inbox, thumbnails, (item, target) => _ = PasteItem(item, target));
        picker.Park();
    }

    private void ToggleHistory()
    {
        if (picker is { IsOpen: true })
        {
            picker.Cancel();
            return;
        }
        var started = PressedAt();
        var target = Native.ForegroundWindow();
        clipboard?.Settle();
        picker ??= new HistoryPicker(inbox, thumbnails, (item, to) => _ = PasteItem(item, to));
        picker.Open(Forms.Cursor.Position, target);
        application.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Timing.Log("history → shown", started));
    }

    private async Task PasteItem(CaptureItem item, IntPtr target)
    {
        if (clipboard is null) return;
        try
        {
            long focused;
            if (item.Text is not null)
            {
                ClipboardShot.SetText(clipboard.Handle, item.Kind == CaptureKind.Dictation ? PasteText.For(target, item.Text) : item.Text);
                inbox.Touch(item.Id);
                focused = FocusForPaste(target);
            }
            else
            {
                var data = inbox.FileData(item.Id);
                if (data is null) return;
                focused = FocusForPaste(target);
                var shot = await Task.Run(() => ClipboardShot.FromPng(data)).ConfigureAwait(true);
                shot.Set(clipboard.Handle);
                inbox.Touch(item.Id);
            }
            var rest = PasteDelay - System.Diagnostics.Stopwatch.GetElapsedTime(focused);
            if (rest > TimeSpan.Zero) await Task.Delay(rest).ConfigureAwait(true);
            Native.SendPaste();
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
        }
    }

    private static long FocusForPaste(IntPtr target)
    {
        if (target != IntPtr.Zero) Native.BringToFront(target);
        return Timing.Now;
    }

    private async Task AnnotateCard(CornerCard card)
    {
        if (card.Shot.VideoPath is not null) return;
        var png = await card.Shot.Png.ConfigureAwait(true);
        var display = card.Shot.Display;
        var scale = Native.DpiAt(display.X + (display.Width / 2), display.Y + (display.Height / 2)) / 96.0;
        var editor = new MarkupEditor(MarkupEditor.Decode(png), scale, edited => ApplyMarkup(card, edited));
        editor.Show();
        editor.Activate();
    }

    private async Task BackdropCard(CornerCard card)
    {
        if (card.Shot.VideoPath is not null) return;
        var png = await card.Shot.Png.ConfigureAwait(true);
        var display = card.Shot.Display;
        var scale = Native.DpiAt(display.X + (display.Width / 2), display.Y + (display.Height / 2)) / 96.0;
        var editor = new BackdropEditor(MarkupEditor.Decode(png), scale, edited => ApplyMarkup(card, edited));
        editor.Show();
        editor.Activate();
    }

    private void ApplyMarkup(CornerCard card, byte[] png)
    {
        var shot = card.Shot;
        var image = MarkupEditor.Decode(png);
        var factor = Math.Min(1.0, Math.Min(CornerCards.Width * 3 / image.PixelWidth, CornerCards.Height * 3 / image.PixelHeight));
        var thumbnail = new System.Windows.Media.Imaging.TransformedBitmap(image, new System.Windows.Media.ScaleTransform(factor, factor));
        thumbnail.Freeze();
        card.Load(new CardShot(Task.FromResult(png), thumbnail, shot.CreatedAt, shot.Display) { InboxId = shot.InboxId });
        savedFiles.Remove(card);
        if (shot.InboxId is { } id)
        {
            inbox.UpdateFile(id, png);
            thumbnails.Remember(id, thumbnail);
        }
        if (settings.Current.CopyToClipboard && hotKeys is not null) ClipboardShot.FromPng(png).Set(hotKeys.Handle);
    }

    private void PinCard(CornerCard card)
    {
        if (card.Shot.VideoPath is not null || pins is null) return;
        var display = card.Shot.Display;
        pins.Pin(card.Shot.Png.Result, new System.Drawing.Point(display.X + (display.Width / 2), display.Y + (display.Height / 2)));
        cards?.Close(card);
    }

    private void CopyCard(CornerCard card)
    {
        if (hotKeys is null) return;
        if (card.Shot.VideoPath is { } video)
        {
            var files = new System.Collections.Specialized.StringCollection { video };
            var data = new DataObject();
            data.SetFileDropList(files);
            data.SetData("Navi.Own", new MemoryStream([1]));
            Clipboard.SetDataObject(data, copy: true);
        }
        else
        {
            ClipboardShot.FromPng(card.Shot.Png.Result).Set(hotKeys.Handle);
        }
        if (card.Shot.InboxId is { } id) inbox.Touch(id);
        card.ShowCopied();
        if (!System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.LeftAlt) && !System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.RightAlt)) cards?.Close(card);
    }

    private string? SaveCard(CornerCard card, bool close)
    {
        if (savedFiles.TryGetValue(card, out var saved) && File.Exists(saved))
        {
            if (close) cards?.Close(card);
            return saved;
        }
        var folder = CaptureFiles.SaveFolder(settings.Current.SaveFolder, ScreenCapture.ScreenshotsFolder(), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        try
        {
            Directory.CreateDirectory(folder);
            var video = card.Shot.VideoPath;
            var path = CaptureFiles.UniquePath(folder, CaptureFiles.FileName(card.Shot.CreatedAt.ToLocalTime(), video is null ? "png" : "mp4"), File.Exists);
            if (video is null) File.WriteAllBytes(path, card.Shot.Png.Result);
            else File.Copy(video, path);
            savedFiles.AddOrUpdate(card, path);
            if (close) cards?.Close(card);
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write($"Could not save the shot: {error.Message}");
            System.Media.SystemSounds.Beep.Play();
            return null;
        }
    }

    private void ShowCardInExplorer(CornerCard card)
    {
        var path = SaveCard(card, close: false);
        if (path is null) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
    }

    private static void AfterMenuCloses(Action action)
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = MenuFade };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    private void Toggle(Action show)
    {
        if (open is { IsVisible: true })
        {
            open.CloseAll();
            return;
        }
        show();
    }

    private void ShowMenu(System.Drawing.Point at)
    {
        var state = new MenuState(settings.Current.ShortcutStyle, IsRecording: recorder is not null, HasPins: pins?.HasPins ?? false, HasCards: cards?.HasCards ?? false);
        var rightClicks = new Dictionary<MenuCommand, Action> { [MenuCommand.Settings] = () => application.Dispatcher.BeginInvoke(ShowUsage) };
        var menu = new MenuPanel(NaviMenuModel.Build(state), Built.Contains, Run, rightClicks: rightClicks);
        Present(menu, at);
    }

    private void ShowSettings(SettingsPage? page = null)
    {
        if (settingsWindow is null)
        {
            var window = new SettingsWindow(settings, inbox, vocabulary, updater.CheckNow);
            window.Closed += (_, _) => { if (settingsWindow == window) settingsWindow = null; };
            settingsWindow = window;
        }
        settingsWindow.Open(page);
    }

    private void ShowUsage()
    {
        if (usageWindow is null)
        {
            var window = new UsageWindow();
            window.Closed += (_, _) => { if (usageWindow == window) usageWindow = null; };
            usageWindow = window;
        }
        usageWindow.Open();
    }

    private void AskAboutUsage()
    {
        if (usagePrompt is not null || settings.Current.AskedAboutUsage) return;
        var prompt = new UsagePrompt(settings);
        prompt.Closed += (_, _) => { if (usagePrompt == prompt) usagePrompt = null; };
        usagePrompt = prompt;
        prompt.Show();
        prompt.Activate();
    }

    private void Present(NaviPopup popup, System.Drawing.Point at)
    {
        open?.CloseAll();
        open = popup;
        popup.Closed += (_, _) => { if (open == popup) open = null; };
        popup.ShowAt(at, PopupAnchor.AboveLeft);
    }

    private void Run(MenuCommand command)
    {
        switch (command)
        {
            case MenuCommand.CaptureArea:
                AfterMenuCloses(() => CaptureArea());
                break;
            case MenuCommand.CaptureFullscreen:
                AfterMenuCloses(CaptureFullscreen);
                break;
            case MenuCommand.AllInOne:
                AfterMenuCloses(CaptureAllInOne);
                break;
            case MenuCommand.ScrollingCapture:
                AfterMenuCloses(() => CaptureArea(forScroll: true));
                break;
            case MenuCommand.CaptureText:
                AfterMenuCloses(() => CaptureArea(forText: true));
                break;
            case MenuCommand.Timer3:
                AfterMenuCloses(() => CaptureArea(timer: 3));
                break;
            case MenuCommand.Timer5:
                AfterMenuCloses(() => CaptureArea(timer: 5));
                break;
            case MenuCommand.Timer10:
                AfterMenuCloses(() => CaptureArea(timer: 10));
                break;
            case MenuCommand.RecordScreen:
            case MenuCommand.StopRecording:
                AfterMenuCloses(ToggleRecording);
                break;
            case MenuCommand.UnlockPinnedShots:
                pins?.UnlockAll();
                break;
            case MenuCommand.ClosePinnedShots:
                pins?.CloseAll();
                break;
            case MenuCommand.CloseAllCards:
                cards?.CloseAll();
                break;
            case MenuCommand.OpenHistory:
                AfterMenuCloses(ToggleHistory);
                break;
            case MenuCommand.Settings:
                application.Dispatcher.BeginInvoke(() => ShowSettings());
                break;
            case MenuCommand.Quit:
                application.Shutdown();
                break;
            default:
                ErrorLog.Write($"{command} is not built yet on Windows");
                break;
        }
    }
}
