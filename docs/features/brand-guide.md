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
