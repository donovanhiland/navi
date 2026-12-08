using System.Runtime.InteropServices;
using Navi.Core;

namespace Navi.App;

public sealed unsafe class DesktopDuplication : IDisposable
{
    private const int WaitTimeout = unchecked((int)0x887A0027);
    private const uint FormatBgra = 87;
    private const uint UsageStaging = 3;
    private const uint CpuRead = 0x20000;
    private const uint MapRead = 1;

    private static readonly Guid DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid DxgiOutput1 = new("00cddea8-939b-4b83-a340-a685226666cc");
    private static readonly Guid Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private readonly List<Output> outputs = [];
    private IntPtr device;
    private IntPtr context;

    private DesktopDuplication()
    {
    }

    public static DesktopDuplication? TryCreate()
    {
        var duplication = new DesktopDuplication();
        try
        {
            if (duplication.Open()) return duplication;
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write($"Desktop duplication is off: {error.Message}");
        }
        duplication.Dispose();
        return null;
    }

    public bool TryGrab(PixelRect rect, Frame target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var covered = 0L;
        foreach (var output in outputs)
        {
            var part = Intersect(rect, output.Desktop);
            if (part.IsEmpty) continue;
            if (!output.Copy(context, 0)) return false;
            output.Read(context, part, rect, target);
            covered += (long)part.Width * part.Height;
        }
        return covered == (long)rect.Width * rect.Height;
    }

    public void Prime()
    {
        foreach (var output in outputs) output.Copy(context, 250);
    }

    public void Dispose()
    {
        foreach (var output in outputs) output.Dispose();
        outputs.Clear();
        Release(ref context);
        Release(ref device);
    }

    private static PixelRect Intersect(PixelRect a, PixelRect b)
    {
        var x = Math.Max(a.X, b.X);
        var y = Math.Max(a.Y, b.Y);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        return right <= x || bottom <= y ? default : new PixelRect(x, y, right - x, bottom - y);
    }

    private static void Release(ref IntPtr unknown)
    {
        if (unknown == IntPtr.Zero) return;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Method(unknown, 2))(unknown);
        unknown = IntPtr.Zero;
    }

    private static void* Method(IntPtr unknown, int slot) => (*(void***)unknown)[slot];

    private static IntPtr Query(IntPtr unknown, Guid id)
    {
        IntPtr result;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Method(unknown, 0))(unknown, &id, &result);
        return hr < 0 ? IntPtr.Zero : result;
    }

    private bool Open()
    {
        IntPtr createdDevice, createdContext;
        int level;
        var hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, &createdDevice, &level, &createdContext);
        if (hr < 0)
        {
            ErrorLog.Write($"D3D11CreateDevice failed: 0x{hr:X8}");
            return false;
        }
        device = createdDevice;
        context = createdContext;
        var dxgiDevice = Query(device, DxgiDevice);
        if (dxgiDevice == IntPtr.Zero) return false;
        IntPtr adapter;
        hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Method(dxgiDevice, 7))(dxgiDevice, &adapter);
        Release(ref dxgiDevice);
        if (hr < 0) return false;
        for (uint i = 0; ; i++)
        {
            IntPtr output;
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Method(adapter, 7))(adapter, i, &output);
            if (hr < 0) break;
            var opened = Output.Open(device, output);
            Release(ref output);
            if (opened is null)
            {
                Release(ref adapter);
                return false;
            }
            outputs.Add(opened);
        }
        Release(ref adapter);
        return outputs.Count > 0;
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint levelCount, uint sdkVersion, IntPtr* device, int* level, IntPtr* context);

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputDesc
    {
        public fixed char DeviceName[32];
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int Attached;
        public uint Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDesc
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public uint SampleCount;
        public uint SampleQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CpuAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped
    {
        public IntPtr Data;
        public uint RowPitch;
        public uint DepthPitch;
    }

    private sealed class Output : IDisposable
    {
        private readonly IntPtr device;
        private IntPtr duplication;
        private IntPtr staging;
        private bool hasFrame;
        private int textureWidth;
        private int textureHeight;

        private Output(IntPtr device, IntPtr duplication, PixelRect desktop, uint rotation)
        {
            this.device = device;
            this.duplication = duplication;
            Desktop = desktop;
            Rotation = rotation;
        }

        public PixelRect Desktop { get; }

        public uint Rotation { get; }

        public static Output? Open(IntPtr device, IntPtr output)
        {
            OutputDesc outputDesc;
            if (((delegate* unmanaged[Stdcall]<IntPtr, OutputDesc*, int>)Method(output, 7))(output, &outputDesc) < 0) return null;
            if (outputDesc.Attached == 0) return null;
            var output1 = Query(output, DxgiOutput1);
            if (output1 == IntPtr.Zero) return null;
            IntPtr duplication;
            var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Method(output1, 22))(output1, device, &duplication);
            Release(ref output1);
            if (hr < 0)
            {
                ErrorLog.Write($"DuplicateOutput failed: 0x{hr:X8}");
                return null;
            }
            var desktop = new PixelRect(outputDesc.Left, outputDesc.Top, outputDesc.Right - outputDesc.Left, outputDesc.Bottom - outputDesc.Top);
            return new Output(device, duplication, desktop, outputDesc.Rotation);
        }

        public bool Copy(IntPtr context, uint wait)
        {
            var info = stackalloc byte[64];
            IntPtr resource;
            var hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, IntPtr*, int>)Method(duplication, 8))(duplication, hasFrame ? wait : 250u, info, &resource);
            if (hr == WaitTimeout) return hasFrame;
            if (hr < 0)
            {
                ErrorLog.Write($"AcquireNextFrame failed: 0x{hr:X8}");
                return false;
            }
            try
            {
                var texture = Query(resource, Texture2D);
                if (texture == IntPtr.Zero) return false;
                try
                {
                    if (staging == IntPtr.Zero && !MakeStaging(texture)) return false;
                    ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Method(context, 47))(context, staging, texture);
                }
                finally
                {
                    Release(ref texture);
                }
                hasFrame = true;
                return true;
            }
            finally
            {
                Release(ref resource);
                ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(duplication, 14))(duplication);
            }
        }

        public void Read(IntPtr context, PixelRect part, PixelRect frameRect, Frame target)
        {
            Mapped mapped;
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, Mapped*, int>)Method(context, 14))(context, staging, 0, MapRead, 0, &mapped) < 0) return;
            try
            {
                var source = (byte*)mapped.Data;
                var pitch = (long)mapped.RowPitch;
                var output = (byte*)target.Bits;
                var stride = (long)target.Stride;
                var rotation = Rotation;
                var width = Desktop.Width;
                var height = Desktop.Height;
                var desktop = Desktop;
                const int Tile = 32;
                var tiles = (part.Height + Tile - 1) / Tile;
                Parallel.For(0, tiles, tile =>
                {
                    var firstRow = tile * Tile;
                    var lastRow = Math.Min(part.Height, firstRow + Tile);
                    var x0 = part.X - desktop.X;
                    if (rotation <= 1)
                    {
                        for (var row = firstRow; row < lastRow; row++)
                        {
                            var y = part.Y + row - desktop.Y;
                            var dest = output + ((part.Y + row - frameRect.Y) * stride) + ((part.X - frameRect.X) * 4L);
                            Buffer.MemoryCopy(source + (y * pitch) + (x0 * 4L), dest, part.Width * 4L, part.Width * 4L);
                        }
                        return;
                    }
                    for (var firstColumn = 0; firstColumn < part.Width; firstColumn += Tile)
                    {
                        var lastColumn = Math.Min(part.Width, firstColumn + Tile);
                        for (var row = firstRow; row < lastRow; row++)
                        {
                            var y = part.Y + row - desktop.Y;
                            var dest = (uint*)(output + ((part.Y + row - frameRect.Y) * stride) + ((part.X - frameRect.X) * 4L));
                            for (var i = firstColumn; i < lastColumn; i++)
                            {
                                var x = x0 + i;
                                var (tx, ty) = rotation switch
                                {
                                    2 => (y, width - 1 - x),
                                    3 => (width - 1 - x, height - 1 - y),
                                    _ => (height - 1 - y, x),
                                };
                                dest[i] = *(uint*)(source + (ty * pitch) + (tx * 4L));
                            }
                        }
                    }
                });
            }
            finally
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Method(context, 15))(context, staging, 0);
            }
        }

        public void Dispose()
        {
            Release(ref staging);
            Release(ref duplication);
        }

        private bool MakeStaging(IntPtr texture)
        {
            TextureDesc desc;
            ((delegate* unmanaged[Stdcall]<IntPtr, TextureDesc*, void>)Method(texture, 10))(texture, &desc);
            textureWidth = (int)desc.Width;
            textureHeight = (int)desc.Height;
            var expectedWidth = Rotation is 2 or 4 ? Desktop.Height : Desktop.Width;
            var expectedHeight = Rotation is 2 or 4 ? Desktop.Width : Desktop.Height;
            if (textureWidth != expectedWidth || textureHeight != expectedHeight || desc.Format != FormatBgra)
            {
                ErrorLog.Write($"Desktop duplication gave a {textureWidth}×{textureHeight} texture (format {desc.Format}) for {Desktop}");
                return false;
            }
            desc.MipLevels = 1;
            desc.ArraySize = 1;
            desc.SampleCount = 1;
            desc.SampleQuality = 0;
            desc.Usage = UsageStaging;
            desc.BindFlags = 0;
            desc.CpuAccessFlags = CpuRead;
            desc.MiscFlags = 0;
            IntPtr created;
            if (((delegate* unmanaged[Stdcall]<IntPtr, TextureDesc*, IntPtr, IntPtr*, int>)Method(device, 5))(device, &desc, IntPtr.Zero, &created) < 0) return false;
            staging = created;
            return true;
        }
    }
}
