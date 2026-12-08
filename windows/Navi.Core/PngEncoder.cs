using System.Buffers.Binary;
using System.IO.Compression;

namespace Navi.Core;

public static class PngEncoder
{
    public const int CompressionLevel = 3;

    private const int RowsPerBand = 96;
    private const uint AdlerBase = 65521;
    private const int AdlerChunk = 5552;
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] EncodeBgra(byte[] pixels, int width, int height, int stride)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, width * 4);
        if ((long)stride * (height - 1) + width * 4 > pixels.Length) throw new ArgumentException("The pixel buffer is too small.", nameof(pixels));
        unsafe
        {
            fixed (byte* p = pixels) return EncodeBgra((nint)p, width, height, stride);
        }
    }

    public static unsafe byte[] EncodeBgra(nint pixels, int width, int height, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var bandCount = (height + RowsPerBand - 1) / RowsPerBand;
        var bands = new Band[bandCount];
        Parallel.For(0, bandCount, i =>
        {
            var first = i * RowsPerBand;
            var rows = Math.Min(RowsPerBand, height - first);
            bands[i] = EncodeBand((byte*)pixels, width, stride, first, rows, last: i == bandCount - 1);
        });

        var adler = 1u;
        foreach (var band in bands) adler = AdlerCombine(adler, band.Adler, band.FilteredLength);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 2;

        var size = Signature.Length + ChunkSize(header.Length) + ChunkSize(0);
        foreach (var band in bands) size += ChunkSize(band.Data.Length);
        size += ChunkSize(2) + ChunkSize(4);
        var output = new byte[size];
        var at = 0;
        Signature.CopyTo(output, 0);
        at += Signature.Length;
        at = WriteChunk(output, at, "IHDR"u8, header);
        at = WriteChunk(output, at, "IDAT"u8, [0x78, 0x5E]);
        var offsets = new int[bands.Length];
        for (var i = 0; i < bands.Length; i++)
        {
            offsets[i] = at;
            at += ChunkSize(bands[i].Data.Length);
        }
        Parallel.For(0, bands.Length, i => WriteChunk(output, offsets[i], "IDAT"u8, bands[i].Data));
        var trailer = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(trailer, adler);
        at = WriteChunk(output, at, "IDAT"u8, trailer);
        WriteChunk(output, at, "IEND"u8, []);
        return output;
    }

    internal static uint Adler32(ReadOnlySpan<byte> data)
    {
        uint a = 1, b = 0;
        while (data.Length > 0)
        {
            var n = Math.Min(AdlerChunk, data.Length);
            foreach (var x in data[..n])
            {
                a += x;
                b += a;
            }
            a %= AdlerBase;
            b %= AdlerBase;
            data = data[n..];
        }
        return (b << 16) | a;
    }

    internal static uint AdlerCombine(uint first, uint second, long secondLength)
    {
        var rem = (uint)(secondLength % AdlerBase);
        ulong sum1 = first & 0xFFFF;
        var sum2 = rem * sum1 % AdlerBase;
        sum1 += (second & 0xFFFF) + AdlerBase - 1;
        sum2 += ((first >> 16) & 0xFFFF) + ((second >> 16) & 0xFFFF) + AdlerBase - rem;
        if (sum1 >= AdlerBase) sum1 -= AdlerBase;
        if (sum1 >= AdlerBase) sum1 -= AdlerBase;
        if (sum2 >= AdlerBase << 1) sum2 -= AdlerBase << 1;
        if (sum2 >= AdlerBase) sum2 -= AdlerBase;
        return (uint)(sum1 | (sum2 << 16));
    }

    internal static uint Crc32(uint crc, ReadOnlySpan<byte> data)
    {
        crc = ~crc;
        var table = CrcTable;
        while (data.Length >= 8)
        {
            var one = BinaryPrimitives.ReadUInt32LittleEndian(data) ^ crc;
            var two = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            crc = table[(7 * 256) + (one & 0xFF)] ^ table[(6 * 256) + ((one >> 8) & 0xFF)]
                ^ table[(5 * 256) + ((one >> 16) & 0xFF)] ^ table[(4 * 256) + (one >> 24)]
                ^ table[(3 * 256) + (two & 0xFF)] ^ table[(2 * 256) + ((two >> 8) & 0xFF)]
                ^ table[256 + ((two >> 16) & 0xFF)] ^ table[two >> 24];
            data = data[8..];
        }
        foreach (var x in data) crc = table[(crc ^ x) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    private static unsafe Band EncodeBand(byte* pixels, int width, int stride, int first, int rows, bool last)
    {
        var rowBytes = 1 + (width * 3);
        var filtered = new byte[rowBytes * rows];
        var current = new byte[width * 3];
        var previous = new byte[width * 3];
        var sub = new byte[width * 3];
        var up = new byte[width * 3];
        if (first > 0) ToRgb(pixels + ((long)(first - 1) * stride), previous, width);
        for (var r = 0; r < rows; r++)
        {
            ToRgb(pixels + ((long)(first + r) * stride), current, width);
            var target = filtered.AsSpan(r * rowBytes, rowBytes);
            var subCost = FilterSub(current, sub);
            if (first + r == 0)
            {
                target[0] = 1;
                sub.CopyTo(target[1..]);
            }
            else
            {
                var upCost = FilterUp(current, previous, up);
                target[0] = upCost <= subCost ? (byte)2 : (byte)1;
                (upCost <= subCost ? up : sub).CopyTo(target[1..]);
            }
            (current, previous) = (previous, current);
        }

        using var stream = new MemoryStream(filtered.Length / 4);
        long length;
        var deflate = new DeflateStream(stream, new ZLibCompressionOptions { CompressionLevel = CompressionLevel }, leaveOpen: true);
        try
        {
            deflate.Write(filtered);
            deflate.Flush();
            length = stream.Length;
        }
        finally
        {
            deflate.Dispose();
        }
        if (last) length = stream.Length;
        var data = stream.GetBuffer().AsSpan(0, (int)length).ToArray();
        return new Band(data, Adler32(filtered), filtered.Length);
    }

    private static unsafe void ToRgb(byte* row, byte[] rgb, int width)
    {
        for (int x = 0, o = 0; x < width; x++, o += 3)
        {
            var p = row + (x * 4);
            rgb[o] = p[2];
            rgb[o + 1] = p[1];
            rgb[o + 2] = p[0];
        }
    }

    private static long FilterSub(byte[] row, byte[] output)
    {
        long cost = 0;
        for (var i = 0; i < row.Length; i++)
        {
            var value = (byte)(row[i] - (i >= 3 ? row[i - 3] : 0));
            output[i] = value;
            cost += (sbyte)value is var s && s < 0 ? -s : s;
        }
        return cost;
    }

    private static long FilterUp(byte[] row, byte[] previous, byte[] output)
    {
        long cost = 0;
        for (var i = 0; i < row.Length; i++)
        {
            var value = (byte)(row[i] - previous[i]);
            output[i] = value;
            cost += (sbyte)value is var s && s < 0 ? -s : s;
        }
        return cost;
    }

    private static int ChunkSize(int length) => 12 + length;

    private static int WriteChunk(byte[] output, int at, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        BinaryPrimitives.WriteInt32BigEndian(output.AsSpan(at), data.Length);
        type.CopyTo(output.AsSpan(at + 4));
        data.CopyTo(output.AsSpan(at + 8));
        var crc = Crc32(0, output.AsSpan(at + 4, 4 + data.Length));
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(at + 8 + data.Length), crc);
        return at + ChunkSize(data.Length);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[8 * 256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        for (var n = 0; n < 256; n++)
        {
            for (var s = 1; s < 8; s++) table[(s * 256) + n] = (table[((s - 1) * 256) + n] >> 8) ^ table[table[((s - 1) * 256) + n] & 0xFF];
        }
        return table;
    }

    private sealed record Band(byte[] Data, uint Adler, long FilteredLength);
}
