using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Navi.Core;

namespace Navi.App;

public static class Timing
{
    private static readonly ConcurrentQueue<string> Pending = new();
    private static int flushing;

    public static string FilePath => Path.Combine(NaviPaths.DataDirectory(Program.IsDev), "timing.log");

    public static long Now => Stopwatch.GetTimestamp();

    public static void LogMilliseconds(string step, double ms)
    {
        Pending.Enqueue(string.Create(CultureInfo.InvariantCulture, $"{DateTimeOffset.Now:O} {step}: {ms:F1} ms"));
        if (Interlocked.Exchange(ref flushing, 1) == 0) ThreadPool.UnsafeQueueUserWorkItem(_ => Flush(), null);
    }

    public static void Log(string step, long since) => LogMilliseconds(step, Stopwatch.GetElapsedTime(since).TotalMilliseconds);

    private static void Flush()
    {
        try
        {
            var lines = new List<string>();
            while (Pending.TryDequeue(out var line)) lines.Add(line);
            if (lines.Count == 0) return;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllLines(FilePath, lines);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine(error.Message);
        }
        finally
        {
            Volatile.Write(ref flushing, 0);
            if (!Pending.IsEmpty && Interlocked.Exchange(ref flushing, 1) == 0) ThreadPool.UnsafeQueueUserWorkItem(_ => Flush(), null);
        }
    }
}
