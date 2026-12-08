using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Navi.App;

public sealed unsafe partial class AudioCapture : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    private const uint StreamLoopback = 0x00020000;
    private const uint AutoConvertPcm = 0x80000000;
    private const uint SrcDefaultQuality = 0x08000000;
    private const uint BufferSilent = 0x2;
    private const long SilenceAfterTicks = 50 * TimeSpan.TicksPerMillisecond;

    private static readonly Guid EnumeratorClass = new("bcde0395-e52f-467c-8e3d-c4579291692e");
    private static readonly Guid EnumeratorInterface = new("a95664d2-9614-4f35-a746-de8db63617e6");
    private static readonly Guid AudioClientInterface = new("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2");
    private static readonly Guid CaptureClientInterface = new("c8adbd64-e71e-48a0-a4de-185c395cd317");
    private static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly Lock gate = new();
    private readonly Queue<float> samples = new();
    private readonly bool loopback;
    private readonly Thread thread;
    private IntPtr client;
    private IntPtr capture;
    private volatile bool stopping;
    private long lastPacketAt;

    private AudioCapture(bool loopback, IntPtr client, IntPtr capture)
    {
        this.loopback = loopback;
        this.client = client;
        this.capture = capture;
        thread = new Thread(Run) { IsBackground = true, Name = loopback ? "Navi computer audio" : "Navi microphone", Priority = ThreadPriority.AboveNormal };
    }

    public static AudioCapture? TryStart(bool loopback)
    {
        try
        {
            var made = Open(loopback);
            if (made is null) return null;
            made.lastPacketAt = Stopwatch.GetTimestamp();
            Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(made.client, 10))(made.client), "Start");
            made.thread.Start();
            return made;
        }
        catch (InvalidOperationException error)
        {
            ErrorLog.Write($"{(loopback ? "Computer audio" : "Microphone")} is off: {error.Message}");
            return null;
        }
    }

    public int Available
    {
        get
        {
            lock (gate) return samples.Count / Channels;
        }
    }

    public bool Quiet => loopback && Stopwatch.GetElapsedTime(lastPacketAt).Ticks > SilenceAfterTicks;

    public int Take(Span<float> target, int frames, bool padWithSilence)
    {
        lock (gate)
        {
            var have = Math.Min(frames, samples.Count / Channels);
            for (var i = 0; i < have * Channels; i++) target[i] += samples.Dequeue();
            return padWithSilence ? frames : have;
        }
    }

    public int Drain(List<float> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        lock (gate)
        {
            var count = samples.Count;
            while (samples.Count > 0) into.Add(samples.Dequeue());
            return count;
        }
    }

    public void Dispose()
    {
        stopping = true;
        if (thread.IsAlive) thread.Join(TimeSpan.FromSeconds(1));
        if (client != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(client, 11))(client);
        Release(ref capture);
        Release(ref client);
    }

    private static AudioCapture? Open(bool loopback)
    {
        IntPtr enumerator = IntPtr.Zero, device = IntPtr.Zero, client = IntPtr.Zero, capture = IntPtr.Zero;
        try
        {
            var classId = EnumeratorClass;
            var interfaceId = EnumeratorInterface;
            Check(CoCreateInstance(&classId, IntPtr.Zero, 0x17, &interfaceId, &enumerator), "CoCreateInstance");
            var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, int, IntPtr*, int>)Method(enumerator, 4))(enumerator, loopback ? 0 : 1, 0, &device);
            if (hr < 0) return null;
            var audioId = AudioClientInterface;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, IntPtr, IntPtr*, int>)Method(device, 3))(device, &audioId, 0x17, IntPtr.Zero, &client), "Activate");
            var format = new WaveFormatExtensible
            {
                FormatTag = 0xFFFE,
                Channels = Channels,
                SamplesPerSec = SampleRate,
                AvgBytesPerSec = SampleRate * Channels * 4,
                BlockAlign = Channels * 4,
                BitsPerSample = 32,
                Size = 22,
                ValidBitsPerSample = 32,
                ChannelMask = 0x3,
                SubFormat = FloatSubtype,
            };
            var flags = AutoConvertPcm | SrcDefaultQuality | (loopback ? StreamLoopback : 0);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, int, uint, long, long, WaveFormatExtensible*, IntPtr, int>)Method(client, 3))(client, 0, flags, 2_000_000, 0, &format, IntPtr.Zero), "Initialize");
            var captureId = CaptureClientInterface;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Method(client, 14))(client, &captureId, &capture), "GetService");
            var made = new AudioCapture(loopback, client, capture);
            client = IntPtr.Zero;
            capture = IntPtr.Zero;
            return made;
        }
        finally
        {
            Release(ref capture);
            Release(ref client);
            Release(ref device);
            Release(ref enumerator);
        }
    }

    private void Run()
    {
        while (!stopping)
        {
            Thread.Sleep(10);
            while (true)
            {
                uint packet;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Method(capture, 5))(capture, &packet) < 0 || packet == 0) break;
                byte* data;
                uint frames, flags;
                if (((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, ulong*, ulong*, int>)Method(capture, 3))(capture, &data, &frames, &flags, null, null) < 0) break;
                lock (gate)
                {
                    var values = (float*)data;
                    for (var i = 0; i < frames * Channels; i++) samples.Enqueue((flags & BufferSilent) != 0 ? 0 : values[i]);
                    while (samples.Count > SampleRate * Channels * 5) samples.Dequeue();
                }
                lastPacketAt = Stopwatch.GetTimestamp();
                ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Method(capture, 4))(capture, frames);
            }
        }
    }

    private static void* Method(IntPtr unknown, int slot) => (*(void***)unknown)[slot];

    private static void Release(ref IntPtr unknown)
    {
        if (unknown == IntPtr.Zero) return;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Method(unknown, 2))(unknown);
        unknown = IntPtr.Zero;
    }

    private static void Check(int hr, string step)
    {
        if (hr < 0) throw new InvalidOperationException($"{step} failed: 0x{hr:X8}");
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatExtensible
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
        public ushort ValidBitsPerSample;
        public uint ChannelMask;
        public Guid SubFormat;
    }

    public static void EnsureCom() => _ = CoInitializeEx(IntPtr.Zero, 0);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(IntPtr reserved, uint model);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* classId, IntPtr outer, uint context, Guid* interfaceId, IntPtr* result);
}
