using UniversalDownloader.Core.Enums;
using UniversalDownloader.Core.Interfaces;
using UniversalDownloader.Core.Models;
using UniversalDownloader.TaskManagement;
using UniversalDownloader.TaskManagement.Storage;

namespace UniversalDownloader.Tests;

public sealed class DownloadManagerTests
{
    [Fact]
    public async Task SuccessfulDownload_CompletesAndReportsProgress()
    {
        var folder = NewTempDirectory();
        try
        {
            await using var manager = CreateManager(new SuccessfulDownloader(), folder);
            var item = await manager.AddDownloadAsync("https://example.com/video.mp4", null);

            await WaitUntilAsync(() => item.Status == DownloadStatus.Completed);

            Assert.Equal(100, item.ProgressPercentage);
            Assert.Equal(100, item.DownloadedBytes);
        }
        finally { DeleteTempDirectory(folder); }
    }

    [Fact]
    public async Task Queue_RespectsMaximumConcurrentDownloads()
    {
        var folder = NewTempDirectory();
        var downloader = new GatedDownloader();
        try
        {
            await using var manager = CreateManager(downloader, folder, maxConcurrent: 2);
            var first = await manager.AddDownloadAsync("https://example.com/1.mp4", null);
            var second = await manager.AddDownloadAsync("https://example.com/2.mp4", null);
            var third = await manager.AddDownloadAsync("https://example.com/3.mp4", null);

            await downloader.TwoStarted.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, manager.ActiveCount);
            Assert.Equal(DownloadStatus.Queued, third.Status);

            downloader.Release();
            await WaitUntilAsync(() => new[] { first, second, third }
                .All(item => item.Status == DownloadStatus.Completed));
        }
        finally { DeleteTempDirectory(folder); }
    }

    [Fact]
    public async Task PauseThenResume_RestartsDownload()
    {
        var folder = NewTempDirectory();
        var downloader = new PauseThenSuccessDownloader();
        try
        {
            await using var manager = CreateManager(downloader, folder);
            var item = await manager.AddDownloadAsync("https://example.com/file.mp4", null);
            await downloader.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));

            await manager.PauseAsync(item.Id);
            Assert.Equal(DownloadStatus.Paused, item.Status);

            await manager.ResumeAsync(item.Id);
            await WaitUntilAsync(() => item.Status == DownloadStatus.Completed);
            Assert.Equal(2, downloader.CallCount);
        }
        finally { DeleteTempDirectory(folder); }
    }

    [Fact]
    public async Task Cancel_StopsRunningDownload()
    {
        var folder = NewTempDirectory();
        var downloader = new BlockingDownloader();
        try
        {
            await using var manager = CreateManager(downloader, folder);
            var item = await manager.AddDownloadAsync("https://example.com/file.mp4", null);
            await downloader.Started.WaitAsync(TimeSpan.FromSeconds(5));

            await manager.CancelAsync(item.Id);

            Assert.Equal(DownloadStatus.Cancelled, item.Status);
            Assert.Equal(0, manager.ActiveCount);
        }
        finally { DeleteTempDirectory(folder); }
    }

    [Fact]
    public async Task FailedDownload_CanBeRetried()
    {
        var folder = NewTempDirectory();
        var downloader = new FailOnceDownloader();
        try
        {
            await using var manager = CreateManager(downloader, folder);
            var item = await manager.AddDownloadAsync("https://example.com/file.mp4", null);
            await WaitUntilAsync(() => item.Status == DownloadStatus.Failed);

            await manager.ResumeAsync(item.Id);
            await WaitUntilAsync(() => item.Status == DownloadStatus.Completed);

            Assert.Equal(2, downloader.CallCount);
        }
        finally { DeleteTempDirectory(folder); }
    }

    [Fact]
    public async Task History_RestoresCompletedDownloads()
    {
        var folder = NewTempDirectory();
        try
        {
            var repository = new JsonDownloadHistoryRepository(Path.Combine(folder, "history.json"));
            await using (var manager = CreateManager(new SuccessfulDownloader(), folder, repository))
            {
                var item = await manager.AddDownloadAsync("https://example.com/file.mp4", null);
                await WaitUntilAsync(() => item.Status == DownloadStatus.Completed);
                await manager.ShutdownAsync();
            }

            await using var restored = CreateManager(new SuccessfulDownloader(), folder, repository);
            await restored.LoadHistoryAsync();

            var savedItem = Assert.Single(restored.GetAllDownloads());
            Assert.Equal(DownloadStatus.Completed, savedItem.Status);
            Assert.Equal("https://example.com/file.mp4", savedItem.Url);
        }
        finally { DeleteTempDirectory(folder); }
    }

    [Fact]
    public async Task ClearFinished_RemovesFinishedItems()
    {
        var folder = NewTempDirectory();
        try
        {
            await using var manager = CreateManager(new SuccessfulDownloader(), folder);
            var item = await manager.AddDownloadAsync("https://example.com/file.mp4", null);
            await WaitUntilAsync(() => item.Status == DownloadStatus.Completed);

            var removed = await manager.ClearFinishedAsync();

            Assert.Equal(1, removed);
            Assert.Empty(manager.GetAllDownloads());
        }
        finally { DeleteTempDirectory(folder); }
    }

    private static DownloadManager CreateManager(
        IHttpDownloader downloader,
        string folder,
        IDownloadHistoryRepository? history = null,
        int maxConcurrent = 3) =>
        new(downloader, history, new DownloadManagerOptions
        {
            DefaultDownloadFolder = folder,
            OrganizeByCategory = false,
            MaxConcurrentDownloads = maxConcurrent,
            DeletePartialFileOnCancel = false,
        });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    private static string NewTempDirectory()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"UniversalDownloader-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void DeleteTempDirectory(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void Complete(DownloadItem item)
    {
        item.TotalBytes = 100;
        item.DownloadedBytes = 100;
    }

    private sealed class SuccessfulDownloader : IHttpDownloader
    {
        public Task StartAsync(DownloadItem item, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Complete(item);
            return Task.CompletedTask;
        }

        public void DeletePartialFile(DownloadItem item) { }
    }

    private sealed class GatedDownloader : IHttpDownloader
    {
        private readonly TaskCompletionSource<bool> _twoStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _startedCount;

        public Task TwoStarted => _twoStarted.Task;

        public async Task StartAsync(DownloadItem item, CancellationToken token)
        {
            if (Interlocked.Increment(ref _startedCount) >= 2)
                _twoStarted.TrySetResult(true);

            await _release.Task.WaitAsync(token);
            Complete(item);
        }

        public void Release() => _release.TrySetResult(true);
        public void DeletePartialFile(DownloadItem item) { }
    }

    private sealed class BlockingDownloader : IHttpDownloader
    {
        private readonly TaskCompletionSource<bool> _started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public async Task StartAsync(DownloadItem item, CancellationToken token)
        {
            _started.TrySetResult(true);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        }

        public void DeletePartialFile(DownloadItem item) { }
    }

    private sealed class PauseThenSuccessDownloader : IHttpDownloader
    {
        private readonly TaskCompletionSource<bool> _firstStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);
        public Task FirstStarted => _firstStarted.Task;

        public async Task StartAsync(DownloadItem item, CancellationToken token)
        {
            if (Interlocked.Increment(ref _callCount) == 1)
            {
                _firstStarted.TrySetResult(true);
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }

            token.ThrowIfCancellationRequested();
            Complete(item);
        }

        public void DeletePartialFile(DownloadItem item) { }
    }

    private sealed class FailOnceDownloader : IHttpDownloader
    {
        private int _callCount;
        public int CallCount => Volatile.Read(ref _callCount);

        public Task StartAsync(DownloadItem item, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Interlocked.Increment(ref _callCount) == 1)
            {
                item.ErrorMessage = "Temporary test failure";
                item.Status = DownloadStatus.Failed;
                return Task.CompletedTask;
            }

            Complete(item);
            return Task.CompletedTask;
        }

        public void DeletePartialFile(DownloadItem item) { }
    }
}
