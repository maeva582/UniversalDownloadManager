namespace UniversalDownloader.Core.Interfaces;

/// <summary>
/// A download provider handles one family of source URLs. Providers are
/// evaluated in registration order, with the generic HTTP provider last.
/// </summary>
public interface IDownloadProvider : IHttpDownloader
{
    string Name { get; }

    bool CanHandle(Uri uri);
}
