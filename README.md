# gmsb-codec-ffmpeg

**Universal audio codec plugin** for
[Game Master Sound Board](https://github.com/DevinSanders/game-master-soundboard)
that uses system-installed FFmpeg to decode every common audio format
from a single install: MP3, OGG/Vorbis, FLAC, Opus, AAC, M4A, WMA, AC3,
AIFF, AMR, and more.

An alternative to installing each per-format codec plugin
(`gmsb-codec-mp3`, `gmsb-codec-ogg`, `gmsb-codec-flac`, …) separately.
Pick one approach — installing both leads to resolver-order races for
shared extensions (the host's codec dispatch is first-match-wins).

## Install

**Paid plugin.** The source is open here for reference, but the pre-built
binary is distributed pay-what-you-want on itch.io:

**→ https://dsand64.itch.io/gmsb-codec-ffmpeg**

Download the `.zip` from that page and drop it onto **Settings → Plugin
Manager** in Game Master Sound Board. Restart when prompted, then enable it under **Settings → Plugins**.

## Dependencies

FFmpeg native libraries are required and **not bundled** (they'd add
~70 MB per RID to the zip). Install via your platform's package
manager — `winget install Gyan.FFmpeg`, `brew install ffmpeg`,
`apt install ffmpeg` — or drop the libavcodec / libavformat / libavutil /
libswresample binaries next to this plugin's folder.

If FFmpeg isn't detected at startup, the plugin loads but advertises
zero formats; nothing crashes, the host simply won't route any audio
here.

## Supported formats

| Extension              | Notes                                       |
|------------------------|---------------------------------------------|
| `.mp3`                 | MPEG-1/2 Audio Layer III                    |
| `.ogg`, `.oga`         | Ogg Vorbis                                  |
| `.flac`                | FLAC                                        |
| `.opus`                | Opus                                        |
| `.aac`, `.m4a`, `.m4b` | AAC, including iTunes/Music exports         |
| `.mp4`                 | MP4 container (audio track only)            |
| `.wma`                 | Windows Media Audio                         |
| `.aiff`, `.aif`        | AIFF / AIFF-C                               |
| `.ac3`                 | Dolby AC-3                                  |
| `.amr`                 | Adaptive Multi-Rate                         |
| `.mka`                 | Matroska audio                              |
| `.alac`                | Apple Lossless (raw — typically inside m4a) |

`.wav` is deliberately NOT claimed; Game Master Sound Board's built-in
`WaveFileReader` handles it and there's no advantage to overriding.

## Manifest

| Field     | Value                       |
|-----------|-----------------------------|
| publisher | `github.DevinSanders`       |
| id        | `codec.ffmpeg`              |
| entryDll  | `FfmpegCodecPlugin.dll`     |

## License

Released under the [MIT License](LICENSE).

Third-party components used by this plugin:

- FFmpeg.AutoGen (MIT) bindings to a system-installed FFmpeg (LGPL or GPL depending on build — not bundled).