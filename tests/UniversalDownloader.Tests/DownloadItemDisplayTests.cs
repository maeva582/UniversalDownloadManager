using UniversalDownloader.Core.Enums;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Tests;

public sealed class DownloadItemDisplayTests
{
    [Theory]
    [InlineData(900d, "B/s")]
    [InlineData(1_500d, "KB/s")]
    [InlineData(2_500_000d, "MB/s")]
    [InlineData(3_500_000_000d, "GB/s")]
    public void SpeedText_UsesReadableUnits(double bytesPerSecond, string unit)
    {
        var item = new DownloadItem { BytesPerSecond = bytesPerSecond };

        Assert.EndsWith(unit, item.SpeedText);
    }

    [Fact]
    public void RemainingTimeText_UsesBytesAndSpeed()
    {
        var item = new DownloadItem
        {
            Status = DownloadStatus.Downloading,
            TotalBytes = 100_000,
            DownloadedBytes = 25_000,
            BytesPerSecond = 25_000,
        };

        Assert.Equal("00:03", item.RemainingTimeText);
    }

    [Fact]
    public void RemainingTimeText_ExplainsQueuedAndPausedStates()
    {
        var item = new DownloadItem { Status = DownloadStatus.Queued };
        Assert.Equal("Queued", item.RemainingTimeText);

        item.Status = DownloadStatus.Paused;
        Assert.Equal("Paused", item.RemainingTimeText);
    }
}
