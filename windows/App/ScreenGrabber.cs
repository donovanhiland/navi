using System.Diagnostics;
using Navi.Core;

namespace Navi.App;

public static class ScreenGrabber
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(10);
    private static readonly Lock Gate = new();
    private static readonly Timer IdleTimer = new(_ => Reset(), null, Timeout.Infinite, Timeout.Infinite);
    private static DesktopDuplication? duplication;
    private static long failedAt;
    private static bool opening;

    public static void Warm()
    {
        lock (Gate)
        {
            if (duplication is not null || opening) return;
            opening = true;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var start = Timing.Now;
            var opened = DesktopDuplication.TryCreate();
            opened?.Prime();
            Timing.Log(opened is null ? "duplication failed" : "duplication opened", start);
            lock (Gate)
            {
                opening = false;
                if (opened is null) failedAt = Stopwatch.GetTimestamp();
                else if (duplication is null) duplication = opened;
                else opened.Dispose();
            }
            KeepAlive();
        });
    }

    public static bool TryGrab(PixelRect rect, Frame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        lock (Gate)
        {
            KeepAlive();
            if (duplication is null)
            {
                if (failedAt == 0 || Stopwatch.GetElapsedTime(failedAt) > RetryAfter) ThreadPool.QueueUserWorkItem(_ => Warm());
                return false;
            }
            if (duplication.TryGrab(rect, frame)) return true;
            duplication.Dispose();
            duplication = null;
            failedAt = 0;
            ThreadPool.QueueUserWorkItem(_ => Warm());
            return false;
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            duplication?.Dispose();
            duplication = null;
            failedAt = 0;
        }
    }

    private static void KeepAlive() => IdleTimer.Change(IdleAfter, Timeout.InfiniteTimeSpan);
}
