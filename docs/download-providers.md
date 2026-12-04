# Download provider architecture

The task manager still uses `IHttpDownloader`, but the application now supplies a `DownloadProviderRouter`. The router delegates each URL to the first `IDownloadProvider` whose `CanHandle(Uri)` returns `true`.

## Registration order

The app registers `YtDlpProvider` before `HttpDownloader`. It handles supported video and social-media page URLs; the generic HTTP provider remains responsible for direct file links. `YtDlpProvider` launches the external `yt-dlp.exe` process and supplies `deno.exe` as its JavaScript runtime when Deno is found.

On Windows, put `yt-dlp.exe` and `deno.exe` beside the app executable or in a `tools` subfolder, or install them in a folder on `PATH`. The YouTube integration also asks yt-dlp to load its EJS challenge component from GitHub, so first use requires network access. The app reports a clear missing-tool error when an executable is absent.

Register specific providers before the generic HTTP provider:

```csharp
var downloader = new DownloadProviderRouter(
    new AuthorizedMediaProvider(/* provider configuration */),
    new HttpDownloader());
```

The provider router keeps site-specific support separate from direct HTTP downloads, without changing the queue, history, or WPF download list.

## Provider responsibilities

An `IDownloadProvider` supplies a name, identifies supported URLs, downloads the media into the `DownloadItem` destination, updates its byte/progress fields, observes cancellation, and removes its own partial output when requested.

Site integrations should use an official download endpoint or API and its required account permissions. A public watch/share page is not itself a media file URL. For example, YouTube Studio provides MP4 downloads for the account owner's uploads; its offline-viewing feature does not provide a file to this application. See the [YouTube download help page](https://support.google.com/youtube/answer/56100?hl=en-GBanswer).
