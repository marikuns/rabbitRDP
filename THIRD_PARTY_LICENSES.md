# Third-party licenses

RabbitRDP is distributed under the GNU Affero General Public License v3.0 or later
(see `LICENSE`). The following third-party components are used by RabbitRDP and
are included in release packages (or fetched for builds) under their own licenses.

| Component | Version | License | Where |
| --- | --- | --- | --- |
| FreeRDP | 3.34.x | Apache License 2.0 | `native/third_party/freerdp`, fetched (not in git) |
| OpenSSL | 3.5.4 | Apache License 2.0 | `native/third_party/openssl`, fetched (not in git) |
| zlib | 1.4.0.1-motley | zlib License | `native/third_party/zlib`, fetched (not in git) |
| FFmpeg (shared, LGPL build) | n9.1 | GNU Lesser General Public License 3.0 | `native/third_party/ffmpeg`, downloaded |
| .NET runtime and libraries | 8.0 | MIT License | framework dependency |
| Avalonia | 11.3.23 | MIT License | NuGet, `RabbitRDP.Avalonia` |
| SkiaSharp | 2.88.9 | MIT License | NuGet, Avalonia rendering |
| Inter font | bundled with `Avalonia.Fonts.Inter` 11.3.23 | SIL Open Font License 1.1 | NuGet, `RabbitRDP.Avalonia` |
| Fluent System Icons (`FluentIcons.Avalonia`) | 2.0.321 | MIT License | NuGet, `RabbitRDP.Avalonia` |
| xUnit, Microsoft.NET.Test.Sdk | current | Apache License 2.0 / MIT | test projects |

## FFmpeg

The release uses a BtbN LGPL shared build and ships only `avcodec`, `avutil` and
`swresample`. The corresponding source is available at:

- <https://github.com/FFmpeg-Builds/FFmpeg-Builds>
- <https://ffmpeg.org/download.html>

The LGPL covers copyright and related rights. It does **not** grant patent rights
for H.264/AVC or other codecs. Users are responsible for obtaining any patent
licenses required in their jurisdiction.

The exact source revision and build information are recorded in
`FFmpeg-SOURCE.txt` inside the release package.

## FreeRDP, OpenSSL and zlib

The sources are not stored in git; they are fetched from upstream at the pinned
commits in `native/third_party/README.md`. The fetched sources keep their original
license headers. Copies of the license texts are placed in `LICENSES/` inside the
release package. FreeRDP has no local modifications — see
`native/third_party/FREERDP-MODIFICATIONS.md`. If a component is updated, its
license text, source revision and modification note must be updated together.

## .NET

RabbitRDP targets .NET 8. The .NET runtime is distributed under the MIT License;
see <https://github.com/dotnet/runtime/blob/main/LICENSE.TXT>.
