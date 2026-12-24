using System.Text;
using Navi.Core;

namespace Navi.Core.Tests;

public sealed class InboxStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "NaviStoreTests-" + Guid.NewGuid().ToString("N"));
    private readonly List<Inbox> opened = [];
    private readonly DateTimeOffset start = DateTimeOffset.FromUnixTimeSeconds(1_000_000);

    private string HistoryPath => Path.Combine(directory, "history.json");

    public void Dispose()
    {
        foreach (var inbox in opened) inbox.Flush();
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void RandomChangesMatchAFullSortEveryTime(int seed)
    {
        const int limit = 12;
        var random = new Random(seed);
        var inbox = Open(limit);
        List<CaptureItem> expected = [];
        for (var step = 0; step < 300; step++)
        {
            var at = start.AddSeconds(random.Next(40));
            var target = expected.Count == 0 ? null : expected[random.Next(expected.Count)];
            switch (random.Next(10))
            {
                case < 4:
                    var text = "text " + random.Next(30);
                    var known = expected.Find(x => x.Text == text);
                    var added = inbox.AddText(text, now: at)!;
                    if (known is null) expected.Add(added);
                    else expected[expected.IndexOf(known)] = known with { LastUsedAt = at, CopyCount = known.CopyCount + 1 };
                    expected = Trim(Sorted(expected), limit);
                    break;
                case < 7 when target is not null:
                    inbox.Touch(target.Id, at);
                    expected[expected.IndexOf(target)] = target with { LastUsedAt = at };
                    expected = Sorted(expected);
                    break;
                case < 9 when target is not null:
                    inbox.TogglePin(target.Id);
                    expected[expected.IndexOf(target)] = target with { Pinned = !target.Pinned };
                    expected = Trim(Sorted(expected), limit);
                    break;
                default:
                    if (target is null) break;
                    inbox.Remove(target.Id);
                    expected.Remove(target);
                    break;
            }
            Assert.Equal(expected, inbox.Items);
        }
        inbox.Flush();
        Assert.Equal(expected, HistoryJson.Decode(File.ReadAllText(HistoryPath)));
        Assert.Equal(expected, Open(limit).Items);
    }

    [Fact]
    public void ManyQuickChangesSaveTheNewestOne()
    {
        var inbox = Open();
        for (var i = 0; i < 300; i++) inbox.AddText("item " + i, now: start.AddSeconds(i));
        inbox.Flush();
        var saved = Open().Items;
        Assert.Equal(200, saved.Count);
        Assert.Equal("item 299", saved[0].Text);
        Assert.Equal(inbox.Items, saved);
        Assert.False(File.Exists(HistoryPath + ".tmp"));
    }

    [Fact]
    public async Task ChangesAreSavedWithoutAFlush()
    {
        var inbox = Open();
        inbox.AddText("one", now: start);
        for (var i = 0; i < 200 && !File.Exists(HistoryPath); i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.Equal("one", Open().Items.Single().Text);
    }

    [Fact]
    public void ItemsReadEarlierDoNotChange()
    {
        var inbox = Open();
        inbox.AddText("one", now: start);
        var before = inbox.Items;
        inbox.AddText("two", now: start.AddSeconds(1));
        inbox.Remove(before[0].Id);
        Assert.Equal(["one"], before.Select(x => x.Text));
    }

    [Fact]
    public void ChangedThenAddedFireOnTheCallingThread()
    {
        var inbox = Open();
        var events = new List<string>();
        var thread = Environment.CurrentManagedThreadId;
        inbox.Changed += (_, _) => events.Add($"changed {inbox.Items.Count} {Environment.CurrentManagedThreadId == thread}");
        inbox.Added += (_, kind) => events.Add($"added {kind} {Environment.CurrentManagedThreadId == thread}");
        inbox.AddText("one", now: start);
        inbox.AddFile([1], "png", CaptureKind.Image, now: start.AddSeconds(1));
        inbox.AddFile([1], "png", CaptureKind.Image, now: start.AddSeconds(2));
        Assert.Equal(["changed 1 True", "added Text True", "changed 2 True", "added Image True", "changed 2 True", "added Image True"], events);
    }

    [Fact]
    public void AnImageCanBeReadRightAfterItIsAdded()
    {
        var inbox = Open();
        for (byte i = 0; i < 20; i++)
        {
            var item = inbox.AddFile([i, 1, 2], "png", CaptureKind.Image, now: start.AddSeconds(i))!;
            Assert.Equal([i, 1, 2], File.ReadAllBytes(inbox.FilePath(item)!));
            Assert.Equal([i, 1, 2], inbox.FileData(item.Id));
        }
    }

    [Fact]
    public void TheSameImageIsKeptOnceBeforeAndAfterItIsSaved()
    {
        var inbox = Open();
        var first = inbox.AddFile([1, 2, 3], "png", CaptureKind.Image, now: start)!;
        Assert.Equal(first.Id, inbox.AddFile([1, 2, 3], "png", CaptureKind.Image, now: start.AddSeconds(1))!.Id);
        Assert.NotEqual(first.Id, inbox.AddFile([1, 2, 4], "png", CaptureKind.Image, now: start.AddSeconds(2))!.Id);
        inbox.Flush();
        Assert.Equal(first.Id, inbox.AddFile([1, 2, 3], "png", CaptureKind.Image, now: start.AddSeconds(3))!.Id);
        Assert.NotEqual(first.Id, inbox.AddFile([1, 2, 3], "png", CaptureKind.Screenshot, now: start.AddSeconds(4))!.Id);
        inbox.Flush();

        var reopened = Open();
        Assert.Equal(first.Id, reopened.AddFile([1, 2, 3], "png", CaptureKind.Image, now: start.AddSeconds(5))!.Id);
        Assert.Equal(4, reopened.Items[0].CopyCount);
        Assert.All(reopened.Items, x => Assert.Equal(64, x.ContentHash.Length));
    }

    [Fact]
    public void AnEditedImageIsMatchedByItsNewPixels()
    {
        var inbox = Open();
        var item = inbox.AddFile([1, 2, 3], "png", CaptureKind.Image, now: start)!;
        Assert.True(inbox.UpdateFile(item.Id, [7, 8, 9, 10]));
        inbox.Flush();
        Assert.Equal([7, 8, 9, 10], inbox.FileData(item.Id));
        Assert.Equal(item.Id, inbox.AddFile([7, 8, 9, 10], "png", CaptureKind.Image, now: start.AddSeconds(1))!.Id);
        Assert.NotEqual(item.Id, inbox.AddFile([1, 2, 3], "png", CaptureKind.Image, now: start.AddSeconds(2))!.Id);
        inbox.Flush();
        Assert.Equal(Inbox.Hash([7, 8, 9, 10]), HistoryJson.Decode(File.ReadAllText(HistoryPath)).Single(x => x.Id == item.Id).ContentHash);
    }

    [Fact]
    public void AnImageThatCannotBeWrittenLeavesTheHistory()
    {
        var inbox = Open();
        inbox.AddText("kept", now: start);
        var blocked = inbox.AddFile([4, 5, 6], "bad\0name", CaptureKind.Image, now: start.AddSeconds(2))!;
        inbox.Flush();
        Assert.DoesNotContain(HistoryJson.Decode(File.ReadAllText(HistoryPath)), x => x.Id == blocked.Id);
        inbox.AddText("next", now: start.AddSeconds(3));
        Assert.DoesNotContain(inbox.Items, x => x.Id == blocked.Id);
        Assert.Contains(inbox.Items, x => x.Text == "kept");
    }

    [Fact]
    public void ASaveThatFailedIsTriedAgainOnFlush()
    {
        var inbox = Open();
        var item = inbox.AddFile([1, 2, 3], "png", CaptureKind.Image, now: start)!;
        inbox.Flush();
        var path = inbox.FilePath(item)!;
        using (new FileStream(HistoryPath + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            inbox.Remove(item.Id);
            inbox.AddText("newest", now: start.AddSeconds(1));
            inbox.Flush();
            Assert.Equal(item.Id, HistoryJson.Decode(File.ReadAllText(HistoryPath)).Single().Id);
            Assert.True(File.Exists(path));
        }
        inbox.Flush();
        Assert.Equal("newest", HistoryJson.Decode(File.ReadAllText(HistoryPath)).Single().Text);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void ARecordingCanBeRemovedWhileItIsHashed()
    {
        Directory.CreateDirectory(directory);
        var source = Path.Combine(directory, "take.mp4");
        File.WriteAllBytes(source, new byte[30_000_000]);
        var inbox = Open();
        var item = inbox.MoveFileIn(source, "mp4", CaptureKind.Recording)!;
        var path = inbox.FilePath(item)!;
        Assert.True(File.Exists(path));
        inbox.Remove(item.Id);
        inbox.Flush();
        Assert.False(File.Exists(path));
        Assert.Empty(HistoryJson.Decode(File.ReadAllText(HistoryPath)));
    }

    [Fact]
    public void ALargeHistoryLoadsInOrder()
    {
        Directory.CreateDirectory(directory);
        var items = Enumerable.Range(0, 3000).Select(i => Item(i, $"{i} \"}},{{\" привет 😀 \\ \n" + new string('x', i % 1800))).ToList();
        File.WriteAllText(HistoryPath, HistoryJson.Encode(items));
        Assert.Equal(items, Open().Items);

        items.Reverse();
        File.WriteAllText(HistoryPath, HistoryJson.Encode(items));
        items.Reverse();
        Assert.Equal(items, Open().Items);
    }

    private CaptureItem Item(int index, string text)
    {
        var at = start.AddSeconds(-index);
        return new CaptureItem(Guid.NewGuid(), CaptureKind.Text, at, at, 1, false, text, null, "Notes", null, Inbox.Hash(Encoding.UTF8.GetBytes(text)));
    }

    private static List<CaptureItem> Sorted(List<CaptureItem> items) => [.. items.OrderByDescending(x => x.Pinned).ThenByDescending(x => x.LastUsedAt)];

    private static List<CaptureItem> Trim(List<CaptureItem> items, int limit)
    {
        var unpinned = 0;
        return [.. items.Where(x => x.Pinned || ++unpinned <= limit)];
    }

    private Inbox Open(int limit = Inbox.DefaultLimit)
    {
        var inbox = new Inbox(directory, limit);
        opened.Add(inbox);
        return inbox;
    }
}
