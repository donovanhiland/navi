using System.Runtime.InteropServices;

namespace Navi.App;

public sealed unsafe partial class MediaWriter : IDisposable
{
    public const long TicksPerSecond = 10_000_000;

    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid Video = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid H264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid Nv12Format = new("3231564e-0000-0010-8000-00aa00389b71");
    private static readonly Guid YuvMatrix = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    private static readonly Guid NominalRange = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    private static readonly Guid AverageBitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid InterlaceMode = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid PixelAspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid HardwareTransforms = new("a634a91c-822b-41b9-a494-4de4643612b0");
    private static readonly Guid Audio = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid Aac = new("00001610-0000-0010-8000-00aa00389b71");
    private static readonly Guid Pcm = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid AudioChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid AudioRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid AudioBits = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid AudioBytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    private static readonly Guid AudioBlockAlign = new("322de230-9eeb-43bd-ab7a-ff412251541d");

    private static int started;

    private IntPtr writer;
    private readonly uint stream;
    private readonly uint? audioStream;
    private readonly int width;
    private readonly int height;
    private readonly long frameTicks;

    private MediaWriter(IntPtr writer, uint stream, uint? audioStream, int width, int height, int fps)
    {
        this.writer = writer;
        this.stream = stream;
        this.audioStream = audioStream;
        this.width = width;
        this.height = height;
        frameTicks = TicksPerSecond / fps;
    }

    public static void Warm()
    {
        if (Interlocked.Exchange(ref started, 1) == 0 && MFStartup(0x00020070, 0) < 0) Volatile.Write(ref started, 0);
    }

    public bool HasAudio => audioStream is not null;

    public static MediaWriter Create(string path, int width, int height, int fps, bool withAudio = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Interlocked.Exchange(ref started, 1) == 0) Check(MFStartup(0x00020070, 0), "MFStartup");
        IntPtr attributes = IntPtr.Zero, writer = IntPtr.Zero, output = IntPtr.Zero, input = IntPtr.Zero;
        try
        {
            Check(MFCreateAttributes(&attributes, 2), "MFCreateAttributes");
            SetUInt32(attributes, HardwareTransforms, 1);
            fixed (char* url = path) Check(MFCreateSinkWriterFromURL(url, IntPtr.Zero, attributes, &writer), "MFCreateSinkWriterFromURL");

            Check(MFCreateMediaType(&output), "MFCreateMediaType");
            SetGuid(output, MajorType, Video);
            SetGuid(output, Subtype, H264);
            SetUInt32(output, YuvMatrix, 1);
            SetUInt32(output, NominalRange, 2);
            SetUInt32(output, AverageBitrate, Bitrate(width, height, fps));
            SetUInt32(output, InterlaceMode, 2);
            SetUInt64(output, FrameSize, ((ulong)width << 32) | (uint)height);
            SetUInt64(output, FrameRate, ((ulong)fps << 32) | 1);
            SetUInt64(output, PixelAspect, (1UL << 32) | 1);
            uint stream;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)Method(writer, 3))(writer, output, &stream), "AddStream");

            Check(MFCreateMediaType(&input), "MFCreateMediaType");
            SetGuid(input, MajorType, Video);
            SetGuid(input, Subtype, Nv12Format);
            SetUInt32(input, YuvMatrix, 1);
            SetUInt32(input, NominalRange, 2);
            SetUInt32(input, InterlaceMode, 2);
            SetUInt64(input, FrameSize, ((ulong)width << 32) | (uint)height);
            SetUInt64(input, FrameRate, ((ulong)fps << 32) | 1);
            SetUInt64(input, PixelAspect, (1UL << 32) | 1);
            SetUInt32(input, DefaultStride, (uint)width);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Method(writer, 4))(writer, stream, input, IntPtr.Zero), "SetInputMediaType");
            uint? audio = withAudio ? AddAudio(writer) : null;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(writer, 5))(writer), "BeginWriting");
            var made = new MediaWriter(writer, stream, audio, width, height, fps);
            writer = IntPtr.Zero;
            return made;
        }
        finally
        {
            Release(ref input);
            Release(ref output);
            Release(ref writer);
            Release(ref attributes);
        }
    }

    public void Write(Frame frame, long time)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var length = (uint)Navi.Core.Nv12.Size(width, height);
        IntPtr buffer = IntPtr.Zero, sample = IntPtr.Zero;
        try
        {
            Check(MFCreateMemoryBuffer(length, &buffer), "MFCreateMemoryBuffer");
            byte* target;
            uint max, current;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)Method(buffer, 3))(buffer, &target, &max, &current), "Lock");
            Navi.Core.Nv12.FromBgra((byte*)frame.Bits, frame.Stride, width, height, target);
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(buffer, 4))(buffer);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Method(buffer, 6))(buffer, length);
            Check(MFCreateSample(&sample), "MFCreateSample");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Method(sample, 42))(sample, buffer), "AddBuffer");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Method(sample, 36))(sample, time), "SetSampleTime");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Method(sample, 38))(sample, frameTicks), "SetSampleDuration");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)Method(writer, 6))(writer, stream, sample), "WriteSample");
        }
        finally
        {
            Release(ref sample);
            Release(ref buffer);
        }
    }

    public void WriteAudio(ReadOnlySpan<short> pcm, long time)
    {
        if (audioStream is not { } index || pcm.IsEmpty) return;
        var length = (uint)(pcm.Length * 2);
        IntPtr buffer = IntPtr.Zero, sample = IntPtr.Zero;
        try
        {
            Check(MFCreateMemoryBuffer(length, &buffer), "MFCreateMemoryBuffer");
            byte* target;
            uint max, current;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)Method(buffer, 3))(buffer, &target, &max, &current), "Lock");
            MemoryMarshal.AsBytes(pcm).CopyTo(new Span<byte>(target, (int)length));
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(buffer, 4))(buffer);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Method(buffer, 6))(buffer, length);
            Check(MFCreateSample(&sample), "MFCreateSample");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Method(sample, 42))(sample, buffer), "AddBuffer");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Method(sample, 36))(sample, time), "SetSampleTime");
            var duration = pcm.Length / AudioCapture.Channels * TicksPerSecond / AudioCapture.SampleRate;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Method(sample, 38))(sample, duration), "SetSampleDuration");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)Method(writer, 6))(writer, index, sample), "WriteSample");
        }
        finally
        {
            Release(ref sample);
            Release(ref buffer);
        }
    }

    public void Finish()
    {
        if (writer == IntPtr.Zero) return;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(writer, 11))(writer), "Finalize");
    }

    public void Dispose() => Release(ref writer);

    private static uint? AddAudio(IntPtr writer)
    {
        IntPtr output = IntPtr.Zero, input = IntPtr.Zero;
        try
        {
            Check(MFCreateMediaType(&output), "MFCreateMediaType");
            SetGuid(output, MajorType, Audio);
            SetGuid(output, Subtype, Aac);
            SetUInt32(output, AudioBits, 16);
            SetUInt32(output, AudioRate, AudioCapture.SampleRate);
            SetUInt32(output, AudioChannels, AudioCapture.Channels);
            SetUInt32(output, AudioBytesPerSecond, 24000);
            uint index;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)Method(writer, 3))(writer, output, &index), "AddStream audio");
            Check(MFCreateMediaType(&input), "MFCreateMediaType");
            SetGuid(input, MajorType, Audio);
            SetGuid(input, Subtype, Pcm);
            SetUInt32(input, AudioBits, 16);
            SetUInt32(input, AudioRate, AudioCapture.SampleRate);
            SetUInt32(input, AudioChannels, AudioCapture.Channels);
            SetUInt32(input, AudioBlockAlign, AudioCapture.Channels * 2);
            SetUInt32(input, AudioBytesPerSecond, AudioCapture.SampleRate * AudioCapture.Channels * 2);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Method(writer, 4))(writer, index, input, IntPtr.Zero), "SetInputMediaType audio");
            return index;
        }
        catch (InvalidOperationException error)
        {
            ErrorLog.Write($"Recording without sound: {error.Message}");
            return null;
        }
        finally
        {
            Release(ref input);
            Release(ref output);
        }
    }

    private static uint Bitrate(int width, int height, int fps) =>
        (uint)Math.Clamp((long)width * height * fps / 6, 2_000_000, 40_000_000);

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

    private static void SetUInt32(IntPtr attributes, Guid key, uint value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Method(attributes, 21))(attributes, &key, value), "SetUINT32");

    private static void SetUInt64(IntPtr attributes, Guid key, ulong value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)Method(attributes, 22))(attributes, &key, value), "SetUINT64");

    private static void SetGuid(IntPtr attributes, Guid key, Guid value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Method(attributes, 24))(attributes, &key, &value), "SetGUID");

    [LibraryImport("mfplat.dll")]
    private static partial int MFStartup(uint version, uint flags);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateAttributes(IntPtr* attributes, uint size);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateMediaType(IntPtr* type);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateMemoryBuffer(uint length, IntPtr* buffer);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateSample(IntPtr* sample);

    [LibraryImport("mfreadwrite.dll")]
    private static partial int MFCreateSinkWriterFromURL(char* url, IntPtr stream, IntPtr attributes, IntPtr* writer);
}
