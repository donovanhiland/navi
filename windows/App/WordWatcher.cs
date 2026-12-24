using Navi.Core;

namespace Navi.App;

public sealed class WordWatcher : IDisposable
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(5);

    private readonly VocabularyStore vocabulary;
    private readonly Inbox inbox;
    private readonly SettingsStore settings;
    private readonly Timer timer;
    private readonly CancellationTokenSource stop = new();
    private readonly Lock reading = new();

    public WordWatcher(VocabularyStore vocabulary, Inbox inbox, SettingsStore settings)
    {
        this.vocabulary = vocabulary ?? throw new ArgumentNullException(nameof(vocabulary));
        this.inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        timer = new Timer(_ => Read());
    }

    public void Start()
    {
        inbox.Changed += OnChanged;
        settings.Changed += OnSettingsChanged;
        LearnSoon();
    }

    public void Dispose()
    {
        inbox.Changed -= OnChanged;
        settings.Changed -= OnSettingsChanged;
        stop.Cancel();
        timer.Dispose();
    }

    private void OnChanged(object? sender, EventArgs e) => LearnSoon();

    private void OnSettingsChanged(object? sender, NaviSettings next) => LearnSoon();

    private void LearnSoon()
    {
        if (settings.Current is { TalkToType: true, LearnWordsFromClipboard: true }) timer.Change(Delay, Timeout.InfiniteTimeSpan);
    }

    private void Read()
    {
        if (stop.IsCancellationRequested || settings.Current is not { TalkToType: true, LearnWordsFromClipboard: true }) return;
        if (!reading.TryEnter())
        {
            LearnSoon();
            return;
        }
        var priority = Thread.CurrentThread.Priority;
        try
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            var started = Timing.Now;
            vocabulary.DropJunk();
            vocabulary.Learn(inbox.Items.Where(i => i.Kind == CaptureKind.Text).Select(i => i.Text).OfType<string>(), stop.Token);
            Timing.Log("clipboard → words learned", started);
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
        }
        finally
        {
            Thread.CurrentThread.Priority = priority;
            reading.Exit();
        }
    }
}
