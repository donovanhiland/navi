using System.Security.Cryptography;

namespace Navi.Core;

internal sealed class PendingFile
{
    private readonly Lock gate = new();
    private volatile byte[]? data;
    private volatile string? hash;
    private volatile bool failed;
    private volatile bool written;

    public PendingFile(Guid id, CaptureKind kind, string path, byte[]? data, SynchronizationContext? owner)
    {
        Id = id;
        Kind = kind;
        Path = path;
        Owner = owner;
        this.data = data;
        written = data is null;
        IsWrite = data is not null;
    }

    public Guid Id { get; }

    public CaptureKind Kind { get; }

    public string Path { get; }

    public SynchronizationContext? Owner { get; }

    public bool IsWrite { get; }

    public string? Hash => hash;

    public bool Failed => failed;

    public Exception? Error { get; private set; }

    public bool Holds(byte[] other, Func<string> otherHash)
    {
        if (failed) return false;
        var bytes = data;
        return bytes is not null ? bytes.AsSpan().SequenceEqual(other) : hash == otherHash();
    }

    public void EnsureWritten()
    {
        if (written || failed) return;
        lock (gate)
        {
            if (written || failed) return;
            try
            {
                Write(data!);
                written = true;
            }
#pragma warning disable CA1031
            catch (Exception error)
#pragma warning restore CA1031
            {
                Error = error;
                failed = true;
                TryDelete();
            }
        }
    }

    public void Finish()
    {
        EnsureWritten();
        if (!failed) hash = Inbox.Hash(data!);
        data = null;
    }

    public void HashFromDisk()
    {
        using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
        hash = Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private void Write(byte[] bytes)
    {
        try
        {
            File.WriteAllBytes(Path, bytes);
        }
        catch (DirectoryNotFoundException)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllBytes(Path, bytes);
        }
    }

    private void TryDelete()
    {
        try
        {
            File.Delete(Path);
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            Error = new AggregateException(Error!, error);
        }
    }
}
