# WorkIQ (local setup)

WorkIQ embeds four open-source editors (storytold Craft apps, Apache-2.0/MIT) from `frontend/public/workiq/<app>/`.
The bundles (~190 MB) are not in git.

| Editor | Source | Notes |
|---|---|---|
| GridCraft 0.19.1, DeckCraft 0.18.1 | official `*-web-*.zip` release bundles (verify SHA256SUMS) | unchanged |
| WordCraft 0.18.1, PdfCraft 0.21.1 | built from the release tag with `trunk build --release` (Rust stable, trunk 0.22.1) | ValuePulse patch: with `?chrome=none` the editor's own Share (Export) / Discord buttons are hidden. Each folder ships `VALUEPULSE-PATCH.diff` + `VALUEPULSE.md` + the original licences |

PdfCraft also needs `models/` (OCR) copied from its release bundle. Serve the folders from the SPA origin (the
`?host=parent` bridge is same-origin only); point iframes at `<app>/index.html`.

Storage: Company page › WorkIQ storage (Azure Blob or Amazon S3/S3-compatible; local disk in development).
Tested with Azurite and adobe/s3mock (`WorkIqLive`), sharing rules with `WorkIqShareLive`.
