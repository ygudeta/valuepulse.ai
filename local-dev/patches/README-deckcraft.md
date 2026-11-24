# DeckCraft (WorkIQ slides editor) patches

`deckcraft-workiq.patch` applies to storytold/deckcraft at 1ec01a0 (vendored in `workiq-vendor/src/deckcraft`).

- Presenter view previews: current slide up to 1280 px (was 640), downscaled by averaging pixels (was
  nearest-pixel, which broke text apart); next slide rendered at 800 px (was 480); pixels sent as base64.
- `apps/deckcraft-web/index.html`: ValuePulse tab icon and title; presenter view opens as its own window
  (a tab hides the slideshow, which then stops).

Rebuild: `cd workiq-vendor/src/deckcraft && git apply ~/Documents/valuepulse/local-dev/patches/deckcraft-workiq.patch`,
then `cd apps/deckcraft-web && ../../../../tools/trunk build --release` and copy `dist/web/*` over
`web-spa-client-prod/public/workiq/deckcraft/` (keep HOSTING.md, LICENSE-*, NOTICE, README.md, _headers).
