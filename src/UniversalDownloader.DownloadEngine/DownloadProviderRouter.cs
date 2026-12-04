using UniversalDownloader.Core.Interfaces;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.DownloadEngine;

/// <summary>
/// Routes each URL to the first registered provider that can handle it.
/// Register site-specific providers before the generic HTTP provider.
/// </summary>
public sealed class DownloadProviderRouter : IHttpDownloader
{
    private readonly IDownloadProvider[] _providers;

    public DownloadProviderRouter(params IDownloadProvider[] providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        if (providers.Length == 0)
            throw new ArgumentException("At least one download provider is required.", nameof(providers));
        if (providers.Any(provider => provider is null))
            throw new ArgumentException("Download providers cannot contain null entries.", nameof(providers));

        _providers = providers.ToArray();
    }

    public IReadOnlyList<IDownloadProvider> Providers => _providers;

    public async Task StartAsync(DownloadItem item, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!Uri.TryCreate(item.Url, UriKind.Absolute, out var uri))
            throw new ArgumentException("The download URL is invalid.", nameof(item));

        var provider = _providers.FirstOrDefault(candidate => candidate.CanHandle(uri));
        if (provider is null)
            throw new NotSupportedException($"No download provider supports {uri.Scheme} URLs.");

        await provider.StartAsync(item, token).ConfigureAwait(false);
    }

    public void DeletePartialFile(DownloadItem item)
    {
        if (Uri.TryCreate(item.Url, UriKind.Absolute, out var uri))
        {
            var provider = _providers.FirstOrDefault(candidate => candidate.CanHandle(uri));
            provider?.DeletePartialFile(item);
            return;
        }

        foreach (var provider in _providers)
            provider.DeletePartialFile(item);
    }
}
