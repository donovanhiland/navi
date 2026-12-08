using System.IO;
using System.Net.Http;
using SherpaOnnx;

namespace Navi.App;

public static class SpeechModel
{
    public const string Name = "parakeet-tdt-0.6b-v3-int8";
    private const string Source = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/main/";

    private static readonly (string File, long Size)[] Files =
    [
        ("tokens.txt", 93_939),
        ("joiner.int8.onnx", 6_355_277),
        ("decoder.int8.onnx", 11_845_274),
        ("encoder.int8.onnx", 652_282_294),
    ];

    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Navi", "Models", Name);

    public static bool Ready => Files.All(f => new FileInfo(Path.Combine(Folder, f.File)) is { Exists: true } info && info.Length == f.Size);

    public static long TotalBytes => Files.Sum(f => f.Size);

    public static async Task<bool> EnsureAsync(IProgress<double>? progress, CancellationToken cancel)
    {
        if (Ready) return true;
        await Gate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (Ready) return true;
            Directory.CreateDirectory(Folder);
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Navi");
            long done = 0;
            foreach (var (file, size) in Files)
            {
                var target = Path.Combine(Folder, file);
                if (new FileInfo(target) is { Exists: true } existing && existing.Length == size)
                {
                    done += size;
                    continue;
                }
                var part = target + ".part";
                using (var response = await http.GetAsync(new Uri(Source + file), HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    await using var input = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
                    await using var output = File.Create(part);
                    var buffer = new byte[1 << 20];
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                        done += read;
                        progress?.Report((double)done / TotalBytes);
                    }
                }
                if (new FileInfo(part).Length != size) throw new IOException($"{file} downloaded with the wrong size");
                File.Move(part, target, overwrite: true);
            }
            return Ready;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException)
        {
            ErrorLog.Write($"Could not download the speech model: {error.Message}");
            return false;
        }
        finally
        {
            Gate.Release();
        }
    }
}

public sealed class Transcriber : IDisposable
{
    private readonly OfflineRecognizer recognizer;
    private readonly Lock gate = new();

    private Transcriber(OfflineRecognizer recognizer)
    {
        this.recognizer = recognizer;
    }

    public static Transcriber? Load()
    {
        if (!SpeechModel.Ready) return null;
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = Path.Combine(SpeechModel.Folder, "encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = Path.Combine(SpeechModel.Folder, "decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = Path.Combine(SpeechModel.Folder, "joiner.int8.onnx");
        config.ModelConfig.Tokens = Path.Combine(SpeechModel.Folder, "tokens.txt");
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
        config.ModelConfig.Provider = "cpu";
        config.DecodingMethod = "greedy_search";
        return new Transcriber(new OfflineRecognizer(config));
    }

    public string Transcribe(float[] samples16k)
    {
        ArgumentNullException.ThrowIfNull(samples16k);
        lock (gate)
        {
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(16000, samples16k);
            recognizer.Decode(stream);
            return stream.Result.Text ?? "";
        }
    }

    public void Dispose() => recognizer.Dispose();
}
