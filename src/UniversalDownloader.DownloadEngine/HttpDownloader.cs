using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using UniversalDownloader.Core.Enums;
using UniversalDownloader.Core.Interfaces;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.DownloadEngine;

public sealed class HttpDownloader : IDownloadProvider
{
    private static readonly TimeSpan StallTimeout =
        TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;

    public string Name => "Direct HTTP/HTTPS file";

    public bool CanHandle(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;

    public HttpDownloader(HttpClient? http = null)
    {
        _http = http ?? new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(
                "UniversalDownloader/1.0");
        }
    }

    private static string PartPath(DownloadItem item) =>
        item.DestinationPath + ".part";

    public void DeletePartialFile(DownloadItem item)
    {
        try
        {
            if (File.Exists(PartPath(item)))
                File.Delete(PartPath(item));
        }
        catch
        {
            // Suppression ignorée en cas d'échec.
        }
    }

    public async Task StartAsync(
        DownloadItem item,
        CancellationToken token)
    {
        if (!Uri.TryCreate(
                item.Url,
                UriKind.Absolute,
                out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp &&
             uri.Scheme != Uri.UriSchemeHttps))
        {
            Fail(item,
                "URL invalide : utilisez une adresse HTTP ou HTTPS.");
            return;
        }

        if (string.IsNullOrWhiteSpace(item.FileName))
        {
            var name = Path.GetFileName(uri.LocalPath);

            item.FileName = string.IsNullOrWhiteSpace(name)
                ? "download.bin"
                : Uri.UnescapeDataString(name);
        }

        if (string.IsNullOrWhiteSpace(item.DestinationPath))
        {
            item.DestinationPath = Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.UserProfile),
                "Downloads",
                item.FileName);
        }

        try
        {
            var directory = Path.GetDirectoryName(
                Path.GetFullPath(item.DestinationPath));

            Directory.CreateDirectory(directory!);

            var part = PartPath(item);

            long existing = File.Exists(part)
                ? new FileInfo(part).Length
                : 0;

            using var request =
                new HttpRequestMessage(HttpMethod.Get, uri);

            if (existing > 0)
                request.Headers.Range =
                    new RangeHeaderValue(existing, null);

            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                token);

            if (response.StatusCode ==
                    HttpStatusCode.RequestedRangeNotSatisfiable &&
                existing > 0)
            {
                DeletePartialFile(item);
                await StartAsync(item, token);
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                Fail(item,
                    $"Erreur serveur : {(int)response.StatusCode} " +
                    $"{response.ReasonPhrase}");
                return;
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mediaType, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase))
            {
                var host = response.RequestMessage?.RequestUri?.Host ?? uri.Host;
                Fail(item,
                    $"Le lien fourni ({host}) renvoie une page web, pas un fichier vidéo ou audio. " +
                    "Utilise un lien direct de téléchargement proposé par le site, ou récupère le fichier " +
                    "depuis l'outil officiel du propriétaire avant de le convertir.");
                return;
            }

            bool resumed =
                existing > 0 &&
                response.StatusCode == HttpStatusCode.PartialContent;

            if (!resumed)
                existing = 0;

            item.TotalBytes =
                response.Content.Headers.ContentLength is long len
                    ? len + existing
                    : null;

            item.DownloadedBytes = existing;
            item.ErrorMessage = null;
            item.Status = DownloadStatus.Downloading;

            await using var source =
                await response.Content.ReadAsStreamAsync(token);

            {
                await using var target = new FileStream(
                    part,
                    resumed ? FileMode.Append : FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    useAsync: true);

                var buffer = new byte[81920];
                var stopwatch = Stopwatch.StartNew();

                long lastBytes = item.DownloadedBytes;
                long lastMs = 0;

                while (true)
                {
                    using var stall =
                        CancellationTokenSource.CreateLinkedTokenSource(token);

                    stall.CancelAfter(StallTimeout);

                    int read;

                    try
                    {
                        read = await source.ReadAsync(
                            buffer,
                            stall.Token);
                    }
                    catch (OperationCanceledException)
                        when (!token.IsCancellationRequested)
                    {
                        Fail(item,
                            "Délai dépassé : le serveur n'envoie plus de données.");
                        return;
                    }

                    if (read == 0)
                        break;

                    await target.WriteAsync(
                        buffer.AsMemory(0, read),
                        token);

                    item.DownloadedBytes += read;

                    if (stopwatch.ElapsedMilliseconds - lastMs >= 500)
                    {
                        item.BytesPerSecond =
                            (item.DownloadedBytes - lastBytes) * 1000.0 /
                            (stopwatch.ElapsedMilliseconds - lastMs);

                        lastBytes = item.DownloadedBytes;
                        lastMs = stopwatch.ElapsedMilliseconds;
                    }
                }

                if (item.TotalBytes is long total &&
                    item.DownloadedBytes < total)
                {
                    Fail(item,
                        "Téléchargement incomplet : connexion interrompue.");
                    return;
                }
            }

            File.Move(
                part,
                item.DestinationPath,
                overwrite: true);

            item.BytesPerSecond = 0;
            item.Status = DownloadStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            item.BytesPerSecond = 0;
            throw;
        }
        catch (HttpRequestException ex)
        {
            Fail(item, $"Erreur réseau : {ex.Message}");
        }
        catch (IOException ex)
        {
            Fail(item, $"Erreur d'écriture : {ex.Message}");
        }
        catch (UnauthorizedAccessException)
        {
            Fail(item,
                "Accès refusé au dossier de destination.");
        }
    }

    private static void Fail(
        DownloadItem item,
        string message)
    {
        item.BytesPerSecond = 0;
        item.ErrorMessage = message;
        item.Status = DownloadStatus.Failed;
    }
}
