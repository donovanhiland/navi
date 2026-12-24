using System.Windows;
using System.Windows.Threading;
using Navi.App;
using Navi.Core;

namespace Navi.History.Bench;

internal sealed class PickerDriver : IDisposable
{
    private readonly Inbox inbox;
    private readonly HistoryPicker picker;

    public PickerDriver(Inbox inbox)
    {
        this.inbox = inbox;
        HistorySearch.Warm(inbox.Items);
        Thumbnails = new HistoryThumbnails(inbox);
        Thumbnails.Prefetch(inbox.Items);
        picker = new HistoryPicker(inbox, Thumbnails, (_, _) => { });
        picker.Park();
    }

    public Window Window => picker;

    public HistoryThumbnails Thumbnails { get; }

    public void Open()
    {
        picker.Open(new System.Drawing.Point(300, 300), IntPtr.Zero);
        picker.Dispatcher.Invoke(DispatcherPriority.Loaded, () => { });
    }

    public void Close()
    {
        picker.Dismiss();
        picker.Park();
    }

    public void Dispose() => picker.Close();

    public void ForgetThumbnails()
    {
        foreach (var item in inbox.Items) Thumbnails.Forget(item.Id);
    }

    public static IReadOnlyList<CaptureItem> Filter(Inbox inbox, string query, HistoryScope scope) =>
        HistoryView.Filter(inbox.Items, query, scope, HistoryPicker.MaxRows);
}
