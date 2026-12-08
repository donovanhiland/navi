using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed record Recording(string Path, TimeSpan Duration, (byte[] Pixels, int Width, int Height) Thumbnail, PixelRect Area);

public sealed partial class ScreenRecorder
{
    public const int FramesPerSecond = 30;
    private const double ClickMs = 450;

    private readonly Thread thread;
    private readonly PixelRect area;
    private readonly string path;
    private readonly bool computerAudio;
    private readonly bool microphone;
    private readonly TaskCompletionSource<Recording> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool stopping;
    private volatile bool cancelled;
    private long startedAt;
    private long audioFrames;
    private readonly List<AudioCapture> sources = [];
    private readonly List<(System.Drawing.Point Point, long At)> clicks = [];
    private readonly bool showClicks;
    private bool buttonWasDown;

    private ScreenRecorder(PixelRect area, string path, bool computerAudio, bool microphone, bool showClicks)
    {
        this.showClicks = showClicks;
        this.area = area;
        this.path = path;
        this.computerAudio = computerAudio;
        this.microphone = microphone;
        thread = new Thread(Run) { IsBackground = true, Name = "Navi recorder", Priority = ThreadPriority.AboveNormal };
    }

    public PixelRect Area => area;

    public TimeSpan Elapsed => startedAt == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(startedAt);

    public static ScreenRecorder Prepare(PixelRect area, string path, bool computerAudio = true, bool microphone = false, bool showClicks = false)
    {
        var even = new PixelRect(area.X, area.Y, Math.Max(2, area.Width & ~1), Math.Max(2, area.Height & ~1));
        var recorder = new ScreenRecorder(even, path, computerAudio, microphone, showClicks);
        recorder.thread.Start();
        return recorder;
    }

    public static ScreenRecorder Start(PixelRect area, string path)
    {
        var recorder = Prepare(area, path);
        recorder.Go();
        return recorder;
    }

    public bool Recording => go.Task.IsCompleted;

    public void Go() => go.TrySetResult();

    public Task<Recording> Stop()
    {
        stopping = true;
        go.TrySetResult();
        return done.Task;
    }

    public void Cancel()
    {
        cancelled = true;
        stopping = true;
        go.TrySetResult();
    }

    private void MixAudio(MediaWriter writer, bool last)
    {
        if (!writer.HasAudio) return;
        var lag = last ? 0 : AudioCapture.SampleRate * 30 / 1000;
        var target = (long)(Elapsed.TotalSeconds * AudioCapture.SampleRate) - lag;
        var need = (int)Math.Min(target - audioFrames, AudioCapture.SampleRate);
        if (need < AudioCapture.SampleRate / 100) return;
        foreach (var source in sources)
        {
            if (!source.Quiet && !last) need = Math.Min(need, source.Available);
        }
        if (need <= 0) return;
        var mix = new float[need * AudioCapture.Channels];
        foreach (var source in sources) source.Take(mix, need, padWithSilence: true);
        var pcm = new short[mix.Length];
        for (var i = 0; i < mix.Length; i++) pcm[i] = (short)Math.Clamp(mix[i] * 32767f, -32768f, 32767f);
        try
        {
            writer.WriteAudio(pcm, audioFrames * MediaWriter.TicksPerSecond / AudioCapture.SampleRate);
        }
        catch (InvalidOperationException error)
        {
            ErrorLog.Write($"Recording sound stopped: {error.Message}");
            foreach (var source in sources) source.Dispose();
            sources.Clear();
        }
        audioFrames += need;
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write($"Could not delete {file}: {error.Message}");
        }
    }

    private void DrawClicks(Frame frame)
    {
        var down = Native.IsDown(0x01) || Native.IsDown(0x02);
        var cursor = Forms.Cursor.Position;
        var now = Stopwatch.GetTimestamp();
        if (down && !buttonWasDown) clicks.Add((cursor, now));
        buttonWasDown = down;
        clicks.RemoveAll(c => Stopwatch.GetElapsedTime(c.At, now).TotalMilliseconds > ClickMs);
        if (clicks.Count == 0 && !down) return;
        var scale = Native.DpiAt(cursor.X, cursor.Y) / 96f;
        using var g = System.Drawing.Graphics.FromHdc(frame.Dc);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        foreach (var (at, when) in clicks)
        {
            var t = (float)(Stopwatch.GetElapsedTime(when, now).TotalMilliseconds / ClickMs);
            var radius = (14 + (16 * t)) * scale;
            var alpha = (int)(230 * (1 - t));
            using var ring = new System.Drawing.Pen(System.Drawing.Color.FromArgb(alpha, 255, 214, 10), 3 * scale);
            g.DrawEllipse(ring, at.X - area.X - radius, at.Y - area.Y - radius, radius * 2, radius * 2);
        }
        if (down)
        {
            var held = 12 * scale;
            using var fill = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(90, 255, 214, 10));
            g.FillEllipse(fill, cursor.X - area.X - held, cursor.Y - area.Y - held, held * 2, held * 2);
        }
    }

    private static void DrawCursor(Frame frame, PixelRect area)
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || (info.Flags & 1) == 0 || info.Cursor == IntPtr.Zero) return;
        if (!GetIconInfo(info.Cursor, out var icon)) return;
        try
        {
            var x = info.X - icon.HotspotX - area.X;
            var y = info.Y - icon.HotspotY - area.Y;
            if (x < -64 || y < -64 || x > area.Width || y > area.Height) return;
            DrawIconEx(frame.Dc, x, y, info.Cursor, 0, 0, 0, IntPtr.Zero, 3);
            Native.GdiFlush();
        }
        finally
        {
            if (icon.Mask != IntPtr.Zero) Native.DeleteObject(icon.Mask);
            if (icon.Color != IntPtr.Zero) Native.DeleteObject(icon.Color);
        }
    }

    private void Run()
    {
        _ = TimeBeginPeriod(1);
        MediaWriter? writer = null;
        Frame? first = null;
        Frame? second = null;
        try
        {
            first = Frame.Blank(area.Width, area.Height);
            second = Frame.Blank(area.Width, area.Height);
            var made = Timing.Now;
            AudioCapture.EnsureCom();
            writer = MediaWriter.Create(path, area.Width, area.Height, FramesPerSecond, computerAudio || microphone);
            Timing.Log("record → encoder ready", made);
            go.Task.Wait();
            if (cancelled)
            {
                writer.Dispose();
                writer = null;
                TryDelete(path);
                done.TrySetCanceled();
                return;
            }
            if (writer.HasAudio)
            {
                if (computerAudio && AudioCapture.TryStart(loopback: true) is { } system) sources.Add(system);
                if (microphone && AudioCapture.TryStart(loopback: false) is { } mic) sources.Add(mic);
            }
            var frameTicks = MediaWriter.TicksPerSecond / FramesPerSecond;
            var interval = Stopwatch.Frequency / FramesPerSecond;
            using var free = new BlockingCollection<Frame>(2) { first, second };
            using var ready = new BlockingCollection<(Frame Frame, long Time)>(2);
            long written = 0;
            Frame last = first;
            var encoder = Task.Factory.StartNew(() =>
            {
                foreach (var (shot, time) in ready.GetConsumingEnumerable())
                {
                    writer.Write(shot, time);
                    written++;
                    MixAudio(writer, false);
                    last = shot;
                    free.Add(shot);
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            startedAt = Stopwatch.GetTimestamp();
            long index = 0;
            try
            {
                while (!stopping && !encoder.IsCompleted)
                {
                    var due = startedAt + (index * interval);
                    var wait = due - Stopwatch.GetTimestamp();
                    if (wait > 0) Thread.Sleep(TimeSpan.FromSeconds((double)wait / Stopwatch.Frequency));
                    if (!free.TryTake(out var shot, 1000)) break;
                    shot.Fill(area);
                    if (showClicks) DrawClicks(shot);
                    DrawCursor(shot, area);
                    ready.Add((shot, index * frameTicks));
                    var now = (Stopwatch.GetTimestamp() - startedAt) / interval;
                    index = Math.Max(index + 1, now);
                }
            }
            finally
            {
                ready.CompleteAdding();
                encoder.Wait();
            }
            MixAudio(writer, true);
            var duration = TimeSpan.FromTicks(index * frameTicks);
            Timing.LogMilliseconds($"record → {written} frames written of {index} ({written * 100 / Math.Max(1, index)}%), length", duration.TotalMilliseconds);
            if (written == 0)
            {
                writer.Dispose();
                writer = null;
                TryDelete(path);
                done.TrySetCanceled();
                return;
            }
            var finishing = Timing.Now;
            writer.Finish();
            Timing.Log("record → finished file", finishing);
            var thumbnail = last.Thumbnail(new PixelRect(0, 0, area.Width, area.Height), 660, 420);
            done.TrySetResult(new Recording(path, duration, thumbnail, area));
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
            done.TrySetException(error);
        }
        finally
        {
            foreach (var source in sources) source.Dispose();
            writer?.Dispose();
            first?.Dispose();
            second?.Dispose();
            _ = TimeEndPeriod(1);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Cursor;
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX;
        public int HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorInfo(ref CursorInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(IntPtr icon, out IconInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, uint step, IntPtr brush, uint flags);

    [LibraryImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static partial uint TimeBeginPeriod(uint period);

    [LibraryImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static partial uint TimeEndPeriod(uint period);
}
