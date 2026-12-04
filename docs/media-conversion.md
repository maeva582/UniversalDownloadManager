# Video to audio conversion

The WPF app now includes a **VIDEO → AUDIO** window. Select a local media file, choose an output file and format, then start the conversion. The converter extracts the first audio track.

Supported formats:

| Format | Quality options |
| --- | --- |
| MP3 | 96, 128, 192, 256, or 320 kbps |
| M4A / AAC | 96, 128, 192, 256, or 320 kbps |
| OGG Vorbis | 96, 128, 192, 256, or 320 kbps |
| FLAC | Lossless |
| WAV | Lossless, 44.1 kHz PCM |

FFmpeg is an external runtime requirement. The app searches its own folder, an `ffmpeg` subfolder, and `PATH`; the converter window also lets you browse to `ffmpeg.exe`. `ffprobe.exe` beside FFmpeg enables percentage progress; without it, conversion still works with an indeterminate progress bar.

Windows builds are linked from the [official FFmpeg download page](https://ffmpeg.org/download.html). This project does not bundle or redistribute FFmpeg binaries.
