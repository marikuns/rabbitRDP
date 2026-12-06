# RabbitRDP source

RabbitRDP is free software under the GNU Affero General Public License v3.0 or
later. The complete corresponding source for the RabbitRDP code in every
published release is available in the public repository:

- Repository: <https://github.com/marikuns/rabbitRDP>
- License: <https://www.gnu.org/licenses/agpl-3.0.html>
- Releases and tags: <https://github.com/marikuns/rabbitRDP/releases>

Each release tag matches the version in `Directory.Build.props`. The source tree
containing `rabbitrdp/`, `RabbitRDP.Avalonia/`, `RabbitRDP.Core/`, `native/`,
`Licensing/`, `server/`, `tests/` and `tools/` is the corresponding source for the
RabbitRDP code in the binary release.

## Third-party sources

The RDP engine, OpenSSL and zlib are **not stored in this repository**. The build
fetches the exact upstream commits listed in `native/third_party/README.md`; the
engine has no local modifications. FFmpeg is
downloaded as an LGPL shared build; see `THIRD_PARTY_LICENSES.md`.

## Build from source

Prerequisites: .NET 8 SDK, MSVC Build Tools (C++), git, CMake, Ninja and
StrawberryPerl for OpenSSL.

```powershell
# 0. fetch RDP engine/OpenSSL/zlib sources (commands: native/third_party/README.md)
# 1. native dependencies (RDP engine/OpenSSL/zlib fetched from upstream)
powershell -File native\fetch-ffmpeg.ps1
powershell -File native\deps.ps1
powershell -File native\freerdp2.ps1
powershell -File native\build.ps1

# 2. client and server
dotnet build RabbitRDP.sln -c Release

# 3. release package
powershell -File tools\build-release.ps1
```

On Linux the shim is built against the distribution's FreeRDP 3 packages:

```bash
bash native/build.sh
dotnet publish RabbitRDP.Avalonia/RabbitRDP.Avalonia.csproj \
    -c Release -r linux-x64 --self-contained true -o publish/linux
tools/build-release-linux.sh          # tar.gz
tools/build-release-linux.sh --appimage
```

A source build does not need a private signing key, a license key or a
`manifest.json`. The client starts in Free mode and works without the license
server.

## License server

The license server is part of the AGPL source. An operator can build and run it
with their own P-256 signing key:

```powershell
powershell -File start-server.ps1 -SigningKeyPath .\signing-key.pem
```

Private keys are never committed and are not part of the release package.

## Website and brand assets

The RabbitRDP website and the brand assets (name, logo, icons) are **not** part of
the AGPL source distribution and are licensed separately as proprietary material.
