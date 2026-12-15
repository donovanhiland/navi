using System.Net.Http;
using System.Text;
using System.Windows.Threading;
using Navi.Core;

namespace Navi.App;

public sealed class Telemetry : IDisposable
{
    public const string Endpoint = "https://navi-telemetry.navi-telemetry.workers.dev";

    private static readonly TimeSpan FirstSend = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SendInterval = TimeSpan.FromHours(1);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly SettingsStore settings;
    private readonly Inbox inbox;
    private readonly TelemetryLog log;
    private readonly DispatcherTimer timer = new() { Interval = FirstSend };
    private NaviSettings last;
    private bool sending;
    private bool forgetPending;

    public Telemetry(SettingsStore settings, Inbox inbox, string directory)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        this.inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        log = new TelemetryLog(directory);
        last = settings.Current;
        timer.Tick += OnTick;
    }

    public static TelemetryClient Client => new(
        "windows",
        Program.IsDev ? "dev" : "release",
        SettingsWindow.AppVersion(),
        Environment.OSVersion.Version.ToString(3));

    public void Start()
    {
        log.Record(TelemetryEvents.Launch, DateTime.Now);
        inbox.Added += OnAdded;
        settings.Changed += OnSettingsChanged;
        timer.Start();
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= OnTick;
        inbox.Added -= OnAdded;
        settings.Changed -= OnSettingsChanged;
    }

    public static async Task<UsageSummary> FetchUsageAsync(CancellationToken cancel)
    {
        using var response = await Http.GetAsync(new Uri(new Uri(Endpoint), "/v1/usage"), cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        return UsageSummary.Parse(json);
    }

    private void OnAdded(object? sender, CaptureKind kind) => log.Record(TelemetryEvents.For(kind), DateTime.Now);

    private void OnSettingsChanged(object? sender, NaviSettings next)
    {
        var before = last;
        last = next;
        if (before.ShareUsage && !next.ShareUsage)
        {
            if (before.AskedAboutUsage)
            {
                forgetPending = true;
                _ = ForgetAsync();
            }
            return;
        }
        var turnedOn = next.ShareUsage && !before.ShareUsage;
        var answered = next.AskedAboutUsage && !before.AskedAboutUsage;
        var renamed = next.UsageName != before.UsageName;
        if (!next.ShareUsage || !(turnedOn || answered || renamed)) return;
        forgetPending = false;
        log.MarkDirty();
        timer.Stop();
        timer.Interval = FirstSend;
        timer.Start();
    }

    private async void OnTick(object? sender, EventArgs e)
    {
        timer.Interval = SendInterval;
        if (forgetPending) await ForgetAsync().ConfigureAwait(true);
        else await SendAsync().ConfigureAwait(true);
    }

    private async Task ForgetAsync()
    {
        if (sending || !forgetPending || settings.Current.ShareUsage) return;
        sending = true;
        try
        {
            if (await PostAsync("/v1/forget", log.ForgetBody()).ConfigureAwait(true)) forgetPending = false;
        }
        finally
        {
            sending = false;
        }
    }

    private async Task SendAsync()
    {
        var current = settings.Current;
        if (sending || !current.ShareUsage || !current.AskedAboutUsage || !log.Dirty) return;
        sending = true;
        try
        {
            var revision = log.Revision;
            var body = log.Report(current.UsageName, Client, DateTime.Now);
            if (await PostAsync("/v1/report", body).ConfigureAwait(true) && settings.Current.ShareUsage) log.MarkSent(revision);
        }
        finally
        {
            sending = false;
        }
    }

    private static async Task<bool> PostAsync(string path, string body)
    {
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(new Uri(new Uri(Endpoint), path), content).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return true;
            ErrorLog.Write($"Usage {path} answered {(int)response.StatusCode}");
            return false;
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write($"Usage {path} failed: {error.Message}");
            return false;
        }
    }
}
