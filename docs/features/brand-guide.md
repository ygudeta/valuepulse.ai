# Brand guide for people and agents building ValuePulse

## User need
Engineers, designers and AI agents who build ValuePulse screens need one place that says what the app looks like today: how to use the logo, which colour tokens to use in light and dark, the type and spacing scales, the icon family and the chart palettes. Today this knowledge lives only in `theme.css`, `AppLogo.tsx` and `associatives.ts`, so each new screen risks hardcoded colours, off-scale spacing and charts that colour-blind users cannot read. This ticket documents the app as it is. It makes **no visual change**.

## Journey
Reader: a builder (person or agent) starting a UI change.
1. Open `docs/design/brand.md`.
2. Logo: read the usage rules (sizes via the `size` prop in rem, gradient from `--color-primary` to `--color-secondary`, clear space, no recolouring) with a do and don't screenshot pair.
3. Colour: read the light and dark token tables (`base-100/200/300`, `primary`, `secondary`, `accent`, `neutral`, `info`, `success`, `warning`, `error`, `tertiary`, `ash`, each with its `-content` colour) taken from `frontend/src/styles/theme.css`.
4. Type and spacing: read the type scale (Inter body, Outfit wordmark, custom sizes `xsx`, `xsd`, `smx`, `smd`) and the spacing and radius scale.
5. Icons: read the icon family rule (iconify with `i-` prefix, `hugeicons` as the main set) and how to choose a glyph.
6. Charts: pick a palette (`pulse`, `classic`, `colorblind`) plus `sequential`, `diverging` and `other`, each colour with its measured contrast ratio on the light and dark card surface.
7. Check the do and don't examples, each with a screenshot from the running app.

Expected at the end: the builder can make a screen using only tokens and scale values from the guide, and can check a chart colour's contrast without opening a tool.

## How this beats the market
1. **Measured contrast beside every chart colour.** Each palette colour is listed with its contrast ratio against the light and dark card surfaces, computed from the values in the code. Numbers sit next to the tokens they come from.
2. **One source for people and agents.** A machine-readable token file (`docs/design/brand.tokens.json`) is published next to the prose and generated from `theme.css` and the palette definitions, so both readers see the same values.
3. **Readable without colour alone.** Every categorical chart example shows the series told apart by label, marker or pattern as well as hue, with a do and don't pair.
4. **Rules for agents building UI.** The guide states which tokens to use, what never to hardcode, and how to prove contrast, in a short checklist an agent can follow.
5. **Real screenshots in both themes.** Do and don't examples use screenshots from the running app in light and dark, not drawings.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Contrast uses the WCAG relative-luminance formula; targets are 4.5:1 for text and 3:1 for chart marks and UI parts, and any colour below its target is flagged in the table instead of hidden.

## Design
Visual decisions for `docs/design/brand.md`. All values are copied from the code as it is today; the builder documents them and changes none of them. Sources: `frontend/src/styles/theme.css`, `frontend/src/elements/AppLogo.tsx`, `frontend/src/core/associatives.ts`. The builder re-reads each file and copies the values again rather than trusting this section, and fixes this section if a value has drifted.

### Page structure of brand.md
H2 sections in this order: Logo, Colour, Typography, Spacing and radius, Icons, Charts, Do and don't, Rules for agents. Each colour, size and palette is a table. Theme tables always show light then dark.

### Logo (`AppLogo.tsx`)
- One SVG, `viewBox="0 0 281 277"`, rendered square. Prop `size` is in rem (default 1; px = rem x root font size). Prop `className` is added after the class `AppLogo`.
- Fill: vertical gradient (y 90 to 350) from `--color-primary` at 0.8 alpha to `--color-secondary` at 0.8 alpha. It follows the theme, so it is never recoloured by hand, never given a hex fill, never a flat colour.
- Sizes used in `frontend/src` today: 1.5rem (header), 3.5rem (sign-in and two-step verification), 4rem (system information), 5rem (full-page loading). Minimum 1rem.
- Clear space: one quarter of the logo width on every side, with nothing overlapping.
- Wordmark: text "ValuePulse" in `font-outfit` (Outfit) only; nothing else in the app uses Outfit.
- Don't: stretch (width must equal height), rotate, add shadow or outline, place on `primary` or `secondary` backgrounds, swap the gradient, redraw the path.

### Colour tokens (copy every row from `theme.css`, light and dark)
Use daisyUI colour classes (`bg-base-100`, `text-base-content`, `text-primary`, `bg-error`). Tokens, each with its `-content` pair except `base-*`, `tertiary` and `ash` which have none:

| Token | Role | Light | Dark |
|---|---|---|---|
| base-100 | cards, panels (the chart surface) | oklch(100% 0 0) | oklch(21.8% 0.007 255) |
| base-200 | page canvas | oklch(97.8% 0.004 258) | oklch(17.6% 0.006 255) |
| base-300 | raised, pressed, borders | oklch(92.6% 0.009 258) | oklch(29% 0.009 255) |
| base-content | body text | oklch(19.5% 0.02 262) | oklch(96.2% 0.004 255) |
| primary / -content | main actions, links, focus | oklch(53.5% 0.2 261) / oklch(99% 0.005 259) | oklch(69% 0.145 251) / oklch(17% 0.03 260) |
| secondary / -content | gradient end, secondary accent | oklch(62% 0.22 334) / oklch(99% 0.005 334) | oklch(70% 0.19 334) / oklch(17% 0.03 334) |
| accent / -content | highlights | oklch(64% 0.13 192) / oklch(99% 0.005 192) | oklch(74% 0.12 192) / oklch(17% 0.03 192) |
| neutral / -content | dark chrome | oklch(29% 0.022 266) / oklch(97% 0.005 266) | oklch(31% 0.014 266) / oklch(92% 0.008 266) |
| info / -content | information | oklch(61% 0.15 240) / oklch(99% 0.005 240) | oklch(71% 0.13 240) / oklch(17% 0.03 240) |
| success / -content | success | oklch(60% 0.145 154) / oklch(99% 0.005 154) | oklch(72% 0.14 154) / oklch(17% 0.03 154) |
| warning / -content | warning | oklch(77% 0.155 74) / oklch(28% 0.06 74) | oklch(81% 0.14 78) / oklch(22% 0.05 78) |
| error / -content | errors, destructive | oklch(59% 0.21 24) / oklch(99% 0.005 24) | oklch(69% 0.18 24) / oklch(17% 0.03 24) |
| tertiary | third accent | oklch(45% 0.24 277.023) | oklch(62% 0.2 277.117) |
| ash | muted text and icons | oklch(49% 0.028 262) | oklch(77% 0.014 258) |

Surface layering: canvas `base-200`, cards `base-100`, raised `base-300`. Flat controls: `--depth: 0`, `--noise: 0`, `--border: 1px`. The table also shows each colour as a hex value (computed from the oklch value by the build script) beside the oklch value. States: hover and active use the daisyUI variants of the same token; disabled uses `base-content` at reduced opacity; focus uses a `primary` ring. The builder states which of these the app does today and does not invent new ones.

### Typography
- `font-sans`: "Inter", ui-sans-serif, system-ui, -apple-system, "Segoe UI", Roboto, sans-serif (variable weight 100 to 900). `font-mono`: ui-monospace, "SF Mono", "JetBrains Mono", Menlo, Consolas, monospace. `font-outfit`: wordmark only. `font-robotoflex` is an alias that resolves to the Inter stack; list it as legacy, not for new code.
- Custom sizes, with the Tailwind `vp:` prefix (for example `vp:text-smx`):

| Class | rem | Line height (as written) |
|---|---|---|
| text-xsx | 0.6875 | calc(0.75 / 0.5625) |
| text-xsd | 0.75 | calc(0.6875 / 0.5625) |
| text-smx | 0.8125 | calc(0.8125 / 0.625) |
| text-smd | 0.9375 | calc(1 / 0.6875) |

Standard Tailwind sizes (`text-sm`, `text-base`, up) apply above `smd`. Text target: 4.5:1 against its surface.

### Spacing and radius
- Spacing: the Tailwind 4 scale, a 0.25rem step (`p-1` = 0.25rem, `p-2` = 0.5rem, `p-4` = 1rem). Never arbitrary pixel values (`p-[13px]`). The builder confirms by search whether the app sets `--spacing` anywhere and documents the answer.
- Radius: `--radius-field` 0.5rem (inputs, buttons), `--radius-box` 0.875rem (cards, panels), `--radius-selector` 0.3125rem in light and 0.375rem in dark (checkbox, toggle, badge). Control sizes: `--size-field` 0.21875rem, `--size-selector` 0.1875rem.
- Containers: extra `max-w` sizes `8xl` 84rem, `9xl` 106rem, `10xl` 132rem, `11xl` 164rem, `12xl` 200rem.

### Icons
- Family: Iconify through the plugin `@iconify/tailwind4`, class prefix `i`, scale 1.2, used as `vp:i-[set--name]`. Main set: `hugeicons`. Also widely used: `solar`, `tabler`, `fluent`, `mdi`, `svg-spinners` (spinners); a few glyphs from other sets remain.
- Fallback glyph: `vp:i-[solar--pulse-line-duotone]`.
- Shared glyphs are listed in `icons` in `associatives.ts`; builders reuse an existing entry and add a new shared one there (many screens still write the class inline). Real examples to show with rendered glyphs: `vp:i-[hugeicons--database]`, `vp:i-[hugeicons--warehouse]`, `vp:i-[hugeicons--library]`, `vp:i-[hugeicons--grid-table]`, `vp:i-[hugeicons--dashboard-speed-01]`, `vp:i-[hugeicons--folder-02]`, `vp:i-[svg-spinners--pulse-rings-3]`.
- Icon colour follows the text colour (`currentColor`): `text-ash` for muted, `text-primary` for active, `text-error` for failure. An icon alone has an accessible name (`aria-label` or a visible label beside it).

### Charts (`associatives.ts`, `palettes`)
Show each palette as swatches with slot number, hex, and two measured contrast columns: against `#ffffff` (light card) and against dark `base-100` (the oklch value above, converted to hex by the script). Mark any value under 3:1 with "below target"; do not hide or fix it. Palettes and rules:
- `pulse` (default, 8 slots), light: #334bcc #ff6917 #3ebfc6 #c9af5a #89497c #406113 #7c74d3 #cf2845; dark: #355edd #f25914 #28a692 #a0832a #c546b0 #117e06 #8d8ad4 #a24f53.
- `classic` (7 slots), light: #3f73b5 #e07b28 #13a090 #d9575b #c9a227 #a86aa3 #5a9e48; dark: #5b8fd6 #d9731f #169e8e #de6669 #b08a12 #b46eaf #5fa64c.
- `colorblind` (6 slots), light: #0072B2 #E69F00 #009E73 #D55E00 #56B4E9 #CC79A7; dark: #4a6fe0 #c98500 #009E73 #D55E00 #2aa3c9 #b8609a.
- `other` (folded small categories, never a palette slot): light #9aa1ad, dark #6b7280.
- `sequential` (magnitude, one hue), light: #dbe7fb #86b6ef #5598e7 #2a78d6 #1c5cab #0d366b; dark: #1d2a44 #184f95 #256abf #3987e5 #6da7ec #b7d3f6.
- `diverging` (signed measure; loss orange, zero grey, gain blue), light: #c2410c #f59e5b #e6e7eb #7fb0e8 #1d4fa8; dark: #f97316 #b45a22 #4a505c #3b6fb8 #8cc0ff.
- Slot order is part of the colour-blind safety: use slots in order, one slot per entity, the same slot in light and dark; never reorder or skip. Sequential and diverging are never used for categories.
- Series are told apart by more than hue: direct label or legend entry plus a marker shape or line style. Chart marks target 3:1 against the card; text 4.5:1. Pale low-end values (`sequential` light slot 1, `diverging` light slot 3) are expected to fall under 3:1 and are marked, not changed.
- Contrast is measured, not estimated: a script in `docs/design/` implements the WCAG relative-luminance formula, reads the hex values from `associatives.ts` and prints the tables. The same script writes `docs/design/brand.tokens.json`.

### Do and don't screenshots
Files in `docs/design/img/`, 1280x800, taken with demo data (no skeleton loaders, no `factory-test` names, no emails), in both themes. At least four pairs, named `<topic>-do-light.png` and `<topic>-dont-light.png` (and `-dark` where the pair is a dark example):
1. Logo: gradient logo at 1.5rem with clear space versus stretched or flat-recoloured logo.
2. Colour, light: card on `base-100` over `base-200` canvas using tokens versus a hardcoded hex card.
3. Colour, dark: same screen in dark with `base-content` text versus pure black and white.
4. Chart: three series by hue only versus the same series with labels and markers (colour-only versus label).
Each screenshot sits under a caption saying what to copy or avoid.

### States, accessibility and copy
- States for every screen shown: loading (skeleton), empty, error (uses `error`), and data. The guide shows the data state; the others are described in a line each.
- Both themes are shown for every colour, chart and screenshot. The theme follows `prefers-color-scheme` (dark is `prefersdark`).
- Copy is plain and neutral: no hype, no fear, no competitor names.

### Handoff note: what this session could not do
`docs/design/brand.md`, the contrast script, `brand.tokens.json` and the screenshots are for the build station. The spec station is limited to `docs/features/**` and `.factory/**`, so this section holds the values but the contrast numbers are **not yet measured**. The builder must run the script and must not copy any contrast number from this section (there are none).

## Metric
- Share of new UI pull requests that need no brand fixes at review (hardcoded colour, off-scale spacing, wrong icon set); target: rising release over release.
- Number of chart colours in the guide with a measured contrast value: 100%.

## Out of scope
- Any change to colours, fonts, spacing, logo or charts. Colours that fail a target are reported, not fixed here.
- An automated brand lint check (follow-up ticket).
- A badge for AI-authored content (follow-up ticket).
- Marketing or website brand material.

## Risk
None. Documentation, a token JSON file and screenshots under `docs/`. No auth, access, secrets, settings, migrations, CI or deletes.
