using UniversalDownloader.Core.Enums;
using UniversalDownloader.Core.Models;
using UniversalDownloader.DownloadEngine;

namespace UniversalDownloader.Tests;

public class HttpDownloaderTests
{
    [Fact]
    public async Task StartAsync_InvalidUrl_ShouldSetFailedStatus()
    {
        // Arrange
        var downloader = new HttpDownloader();

        var item = new DownloadItem
        {
            Url = "adresse-invalide"
        };

        // Act
        await downloader.StartAsync(
            item,
            CancellationToken.None);

        // Assert
        Assert.Equal(
            DownloadStatus.Failed,
            item.Status);

        Assert.NotNull(item.ErrorMessage);
    }

    [Fact]
    public async Task StartAsync_FtpUrl_ShouldBeRejected()
    {
        var downloader = new HttpDownloader();

        var item = new DownloadItem
        {
            Url = "ftp://example.com/file.zip"
        };

        await downloader.StartAsync(
            item,
            CancellationToken.None);

        Assert.Equal(
            DownloadStatus.Failed,
            item.Status);
    }

    [Fact]
    public void DeletePartialFile_ShouldDeletePartFile()
    {
        // Arrange
        var downloader = new HttpDownloader();

        string destination = Path.Combine(
            Path.GetTempPath(),
            Guid.NewGuid() + ".bin");

        var item = new DownloadItem
        {
            Url = "https://example.com/file.bin",
            DestinationPath = destination
        };

        string partPath = destination + ".part";

        File.WriteAllText(partPath, "temporary data");

        // Act
        downloader.DeletePartialFile(item);

        // Assert
        Assert.False(File.Exists(partPath));
    }
}