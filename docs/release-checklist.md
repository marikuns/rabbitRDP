# Release checklist

RabbitRDP 0.27.0 and later support paid automatic updates, so every published
release must be complete.

1. Bump `<Version>` in `Directory.Build.props` with a dedicated
   `chore(repo): bump version to X.Y.Z` commit.
2. Build the Windows package:
   `powershell -File tools\build-release.ps1`.
3. Let the `Release Linux` workflow build the Linux artifacts for the same tag.
4. Upload or verify all three assets in the same **published** (not draft) GitHub
   release:
   - `RabbitRDP-<version>-win-x64.zip`
   - `RabbitRDP-<version>-linux-x64.tar.gz`
   - `RabbitRDP-<version>-x86_64.AppImage`
5. Make sure the tag is `v<version>` and the release is not marked as a
   pre-release. GitHub must attach a `sha256:` digest to every asset; the client
   verifies it before installing.
6. Append the release to the bilingual website changelog in
   `web2/scripts/content/changelog.mjs` (both `ru` and `en` entries with the
   version, date, GitHub Release link and highlights), then rebuild and publish
   the site (`cd web2 && npm run build`, `web2/update-site.ps1`).
7. Smoke-test the update flow with a Pro/VIP key on Windows, Linux tar.gz and
   AppImage: the badge appears, the download completes, the restart prompt is
   shown, and `config.json` plus the license store survive.
8. Verify on Windows and Linux that a legacy `config.json` next to the program is
   migrated to the per-user config directory (`%APPDATA%\rabbitRDP` or
   `~/.config/rabbitRDP`) and that machines and passwords survive.
