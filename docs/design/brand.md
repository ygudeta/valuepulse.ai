# ValuePulse brand guide

For people and agents who build ValuePulse screens. It describes the app **as it is today**; it does not propose changes. Where a value here and the code differ, the code is right and this file needs updating.

| What | Source of truth |
|---|---|
| Colour, type, radius, icons plugin | `frontend/src/styles/theme.css` |
| Logo | `frontend/src/elements/AppLogo.tsx` |
| Chart palettes, icon map | `frontend/src/core/associatives.ts` |
| Same values for machines | [`brand.tokens.json`](brand.tokens.json) |

The colour and chart tables, the palette swatches and `brand.tokens.json` come from [`brand-tokens.mjs`](brand-tokens.mjs). After changing a token or palette, run `node docs/design/brand-tokens.mjs` from the repo root. To check they are current, run `npx vitest run --root ../docs/design --globals` from `frontend/`.

Tailwind classes use the `vp:` prefix, for example `vp:bg-base-100`.

## Logo

Use the `AppLogo` component. Do not copy the SVG.

```ts
m(AppLogo, { size: 1.5 }) // size is in rem; className is added after "AppLogo"
```

- One SVG, `viewBox="0 0 281 277"`, drawn square: width and height are both `size` rem (default 1).
- Fill: a vertical gradient from `--color-primary` (top) to `--color-secondary` (bottom), each at 0.8 alpha. It follows the theme, so never recolour it, give it a hex fill or make it flat.
- Sizes used in the app today:

| Size | Where |
|---|---|
| 1.5rem | header |
| 3.5rem | sign-in and two-step verification pages |
| 4rem | system information page |
| 5rem | full-page loading (with `vp:animate-bounce`) |

- Do not go below 1rem.
- Clear space: keep one quarter of the logo width free on every side.
- The wordmark is set in Outfit (`vp:font-outfit`). Do not retype it in another font.
- Do not stretch, rotate, outline or shadow the logo, place it on a `primary` or `secondary` background, swap the gradient ends or redraw the path.

Clear space and the minimum size are rules for new work; the component does not enforce them.

## Colour

Use the daisyUI colour classes (`vp:bg-base-100`, `vp:text-base-content`, `vp:text-primary`, `vp:bg-error`). Never write a hex value in a screen.

| Token | Role |
|---|---|
| `base-200` | page canvas |
| `base-100` | cards and panels (also the chart surface) |
| `base-300` | raised or pressed areas, borders |
| `base-content` | body text |
| `primary` | main actions, links, focus |
| `secondary` | logo gradient end, second accent |
| `accent` | highlights |
| `neutral` | dark chrome |
| `info`, `success`, `warning`, `error` | status; `error` also marks destructive actions |
| `tertiary` | third accent |
| `ash` | muted text and icons |

A `-content` token is the text colour to use on top of its base colour. `base-100/200/300` share `base-content`; `tertiary` and `ash` have no `-content` pair.

The theme follows `prefers-color-scheme` (dark is marked `prefersdark`). Hex values are the sRGB equivalent of the oklch value.

<!-- generated:colour -->
| Token | Light oklch | Light hex | Dark oklch | Dark hex |
|---|---|---|---|---|
| `base-100` | `oklch(100% 0 0)` | `#ffffff` | `oklch(21.8% 0.007 255)` | `#181a1d` |
| `base-200` | `oklch(97.8% 0.004 258)` | `#f6f8fa` | `oklch(17.6% 0.006 255)` | `#0f1113` |
| `base-300` | `oklch(92.6% 0.009 258)` | `#e3e7ed` | `oklch(29% 0.009 255)` | `#282c30` |
| `base-content` | `oklch(19.5% 0.02 262)` | `#10151e` | `oklch(96.2% 0.004 255)` | `#f1f3f5` |
| `primary` | `oklch(53.5% 0.2 261)` | `#1e63de` | `oklch(69% 0.145 251)` | `#4f9ff1` |
| `primary-content` | `oklch(99% 0.005 259)` | `#fafcff` | `oklch(17% 0.03 260)` | `#080f1c` |
| `secondary` | `oklch(62% 0.22 334)` | `#cf41bb` | `oklch(70% 0.19 334)` | `#e26ace` |
| `secondary-content` | `oklch(99% 0.005 334)` | `#fefbfd` | `oklch(17% 0.03 334)` | `#170a15` |
| `accent` | `oklch(64% 0.13 192)` | `#00a4a0` | `oklch(74% 0.12 192)` | `#28c2be` |
| `accent-content` | `oklch(99% 0.005 192)` | `#f8fdfd` | `oklch(17% 0.03 192)` | `#001313` |
| `neutral` | `oklch(29% 0.022 266)` | `#262b37` | `oklch(31% 0.014 266)` | `#2d3038` |
| `neutral-content` | `oklch(97% 0.005 266)` | `#f3f5f9` | `oklch(92% 0.008 266)` | `#e2e4ea` |
| `info` | `oklch(61% 0.15 240)` | `#008cd3` | `oklch(71% 0.13 240)` | `#47abea` |
| `info-content` | `oklch(99% 0.005 240)` | `#f9fcff` | `oklch(17% 0.03 240)` | `#03111b` |
| `success` | `oklch(60% 0.145 154)` | `#179856` | `oklch(72% 0.14 154)` | `#51be7b` |
| `success-content` | `oklch(99% 0.005 154)` | `#f9fdfa` | `oklch(17% 0.03 154)` | `#051309` |
| `warning` | `oklch(77% 0.155 74)` | `#eea322` | `oklch(81% 0.14 78)` | `#f2b54a` |
| `warning-content` | `oklch(28% 0.06 74)` | `#3a2300` | `oklch(22% 0.05 78)` | `#271700` |
| `error` | `oklch(59% 0.21 24)` | `#df2f39` | `oklch(69% 0.18 24)` | `#f76562` |
| `error-content` | `oklch(99% 0.005 24)` | `#fffafa` | `oklch(17% 0.03 24)` | `#1b0a09` |
| `tertiary` | `oklch(45% 0.24 277.023)` | `#422ad5` | `oklch(62% 0.2 277.117)` | `#6d72fb` |
| `ash` | `oklch(49% 0.028 262)` | `#586171` | `oklch(77% 0.014 258)` | `#afb5bd` |

Contrast of common pairs (text target 4.5:1):

| Pair | Light | Dark |
|---|---|---|
| base-content on base-100 | 18.29:1 | 15.68:1 |
| base-content on base-200 | 17.18:1 | 17.01:1 |
| base-content on base-300 | 14.74:1 | 12.64:1 |
| ash on base-100 | 6.24:1 | 8.44:1 |
| ash on base-200 | 5.87:1 | 9.16:1 |
| primary on base-100 | 5.39:1 | 6.28:1 |
| primary-content on primary | 5.25:1 | 6.90:1 |
| secondary-content on secondary | 3.99:1 **below 4.5:1** | 6.59:1 |
| accent-content on accent | 3.00:1 **below 4.5:1** | 8.66:1 |
| neutral-content on neutral | 12.97:1 | 10.38:1 |
| info-content on info | 3.58:1 **below 4.5:1** | 7.53:1 |
| success-content on success | 3.61:1 **below 4.5:1** | 8.16:1 |
| warning-content on warning | 6.97:1 | 9.50:1 |
| error-content on error | 4.41:1 **below 4.5:1** | 6.39:1 |
| info on base-100 | 3.69:1 **below 4.5:1** | 6.88:1 |
| success on base-100 | 3.71:1 **below 4.5:1** | 7.47:1 |
| warning on base-100 | 2.12:1 **below 4.5:1** | 9.54:1 |
| error on base-100 | 4.56:1 | 5.81:1 |
| tertiary on base-100 | 8.32:1 | 4.53:1 |
<!-- /generated:colour -->

A pair marked **below 4.5:1** is how the app looks today. Do not use it for small body text in new work; it is reported here, not changed.

**States as the app does them today:** hover usually moves to `vp:bg-base-200` or lowers opacity (`vp:hover:opacity-70`); disabled controls are dimmed (for example `vp:disabled:opacity-40`, or `vp:opacity-35` with `vp:cursor-not-allowed` on chart type buttons); focus on buttons and inputs is the daisyUI outline. There is no separate set of state tokens.

## Typography

| Family | Class | Stack | Use |
|---|---|---|---|
| Inter | `vp:font-sans` | `"Inter", ui-sans-serif, system-ui, -apple-system, "Segoe UI", Roboto, sans-serif` | the interface (variable weight 100 to 900) |
| Mono | `vp:font-mono` | `ui-monospace, "SF Mono", "JetBrains Mono", Menlo, Consolas, monospace` | code and data |
| Outfit | `vp:font-outfit` | `"Outfit"` | the brand wordmark |
| (legacy) | `vp:font-robotoflex` | resolves to the Inter stack | not for new code |

Outfit is meant for the wordmark only (`theme.css` says so), but some headings and figures use it today (home, sign-in, chat list, product insights). Do not add new uses.

Custom sizes added by the theme:

| Class | rem | Line height (as written in `theme.css`) |
|---|---|---|
| `vp:text-xsx` | 0.6875rem | `calc(0.75 / 0.5625)` |
| `vp:text-xsd` | 0.75rem | `calc(0.6875 / 0.5625)` |
| `vp:text-smx` | 0.8125rem | `calc(0.8125 / 0.625)` |
| `vp:text-smd` | 0.9375rem | `calc(1 / 0.6875)` |

For everything else use the standard Tailwind sizes (`vp:text-sm`, `vp:text-base` and up). Text needs 4.5:1 against its surface.

## Spacing and radius

**Spacing** is the Tailwind 4 scale, a step of 0.25rem: `vp:p-1` = 0.25rem, `vp:p-2` = 0.5rem, `vp:p-4` = 1rem. The app does not override `--spacing`. Do not use arbitrary pixel values such as `vp:p-[13px]`.

| Token | Light | Dark | Applies to |
|---|---|---|---|
| `--radius-field` | 0.5rem | 0.5rem | inputs, buttons |
| `--radius-box` | 0.875rem | 0.875rem | cards, panels |
| `--radius-selector` | 0.3125rem | 0.375rem | checkbox, toggle, badge |
| `--size-field` | 0.21875rem | 0.21875rem | control size unit |
| `--size-selector` | 0.1875rem | 0.1875rem | selector size unit |

Controls are flat: `--depth: 0`, `--noise: 0`, `--border: 1px`.

Extra container widths: `8xl` 84rem, `9xl` 106rem, `10xl` 132rem, `11xl` 164rem, `12xl` 200rem.

## Icons

Icons come from Iconify through `@iconify/tailwind4`: prefix `i`, scale 1.2, written `vp:i-[<set>--<name>]`.

- **Main set: `hugeicons`.** Use it for a new glyph.
- **Also widely used today:** `solar` (many newer screens), `tabler`, `fluent`, `mdi`.
- **Spinners:** `svg-spinners` (some `eos-icons` and `line-md` exist too).
- A few single glyphs from other sets remain. Do not add more sets.

Reuse an entry from `icons` in `associatives.ts` where one exists, and add new shared glyphs there. Many screens still write the class inline.

| Meaning | Class |
|---|---|
| database | `vp:i-[hugeicons--database]` |
| warehouse | `vp:i-[hugeicons--warehouse]` |
| catalog | `vp:i-[hugeicons--library]` |
| table | `vp:i-[hugeicons--grid-table]` |
| dashboard | `vp:i-[hugeicons--dashboard-speed-01]` |
| folder | `vp:i-[hugeicons--folder-02]` |
| loading | `vp:i-[svg-spinners--pulse-rings-3]` |
| fallback | `vp:i-[solar--pulse-line-duotone]` |

An icon takes the text colour (`currentColor`): `vp:text-ash` when muted, `vp:text-primary` when active, `vp:text-error` for a failure. An icon-only control needs an accessible name (`aria-label`, or a visible label beside it).

## Charts

Palettes live in `$A.colors.palettes` and its neighbours in `associatives.ts`. `pulse` is the default.

- **Slot order is part of colour-blind safety.** Use slots in order, never reorder or skip them, give one entity one slot, and keep that slot in light and dark.
- `colorblind` is the one to offer readers who need the widest separation. The code comment on `palettes` records how the sets were checked for colour-blind separation; this guide measures contrast only.
- `other` is for folded small categories and is never a palette slot.
- `sequential` is for magnitude and `diverging` for signed values (loss orange, zero grey, gain blue). Never use either for categories.
- **Never rely on hue alone.** Name each series with a direct label or legend entry, and tell lines apart with a marker shape or line style as well.
- Chart marks target 3:1 against the card; text targets 4.5:1. A value marked **below target** needs a direct label (and an outline if the mark is small). Pale ends of `sequential` and `diverging` are expected to fall under 3:1.

Swatches in slot order, left to right. The hex values and contrast ratios are in the tables below.

![Swatches of every chart palette on the light card and on the dark card](img/palettes.svg)

<!-- generated:charts -->
Light card `#ffffff`, dark card `#181a1d` (dark `base-100`).

### pulse (default, categories)

| Slot | Light | Contrast on light card | Dark | Contrast on dark card |
|---|---|---|---|---|
| 1 | `#334bcc` | 6.96:1 | `#355edd` | 3.15:1 |
| 2 | `#ff6917` | 2.88:1 **below target** | `#f25914` | 5.16:1 |
| 3 | `#3ebfc6` | 2.22:1 **below target** | `#28a692` | 5.78:1 |
| 4 | `#c9af5a` | 2.15:1 **below target** | `#a0832a` | 4.79:1 |
| 5 | `#89497c` | 6.35:1 | `#c546b0` | 4.05:1 |
| 6 | `#406113` | 7.15:1 | `#117e06` | 3.33:1 |
| 7 | `#7c74d3` | 3.97:1 | `#8d8ad4` | 5.58:1 |
| 8 | `#cf2845` | 5.19:1 | `#a24f53` | 3.14:1 |

### classic (categories)

| Slot | Light | Contrast on light card | Dark | Contrast on dark card |
|---|---|---|---|---|
| 1 | `#3f73b5` | 4.85:1 | `#5b8fd6` | 5.27:1 |
| 2 | `#e07b28` | 2.99:1 **below target** | `#d9731f` | 5.33:1 |
| 3 | `#13a090` | 3.25:1 | `#169e8e` | 5.24:1 |
| 4 | `#d9575b` | 3.84:1 | `#de6669` | 5.16:1 |
| 5 | `#c9a227` | 2.42:1 **below target** | `#b08a12` | 5.39:1 |
| 6 | `#a86aa3` | 4.00:1 | `#b46eaf` | 4.81:1 |
| 7 | `#5a9e48` | 3.27:1 | `#5fa64c` | 5.85:1 |

### colorblind (categories)

| Slot | Light | Contrast on light card | Dark | Contrast on dark card |
|---|---|---|---|---|
| 1 | `#0072B2` | 5.19:1 | `#4a6fe0` | 3.85:1 |
| 2 | `#E69F00` | 2.25:1 **below target** | `#c98500` | 5.68:1 |
| 3 | `#009E73` | 3.42:1 | `#009E73` | 5.10:1 |
| 4 | `#D55E00` | 3.87:1 | `#D55E00` | 4.51:1 |
| 5 | `#56B4E9` | 2.31:1 **below target** | `#2aa3c9` | 5.96:1 |
| 6 | `#CC79A7` | 3.06:1 | `#b8609a` | 4.30:1 |

### sequential (magnitude, one hue)

| Slot | Light | Contrast on light card | Dark | Contrast on dark card |
|---|---|---|---|---|
| 1 | `#dbe7fb` | 1.25:1 **below target** | `#1d2a44` | 1.22:1 **below target** |
| 2 | `#86b6ef` | 2.11:1 **below target** | `#184f95` | 2.15:1 **below target** |
| 3 | `#5598e7` | 2.99:1 **below target** | `#256abf` | 3.23:1 |
| 4 | `#2a78d6` | 4.42:1 | `#3987e5` | 4.79:1 |
| 5 | `#1c5cab` | 6.63:1 | `#6da7ec` | 6.97:1 |
| 6 | `#0d366b` | 11.95:1 | `#b7d3f6` | 11.34:1 |

### diverging (signed measure)

| Slot | Light | Contrast on light card | Dark | Contrast on dark card |
|---|---|---|---|---|
| 1 | `#c2410c` | 5.18:1 | `#f97316` | 6.22:1 |
| 2 | `#f59e5b` | 2.12:1 **below target** | `#b45a22` | 3.68:1 |
| 3 | `#e6e7eb` | 1.24:1 **below target** | `#4a505c` | 2.15:1 **below target** |
| 4 | `#7fb0e8` | 2.26:1 **below target** | `#3b6fb8` | 3.45:1 |
| 5 | `#1d4fa8` | 7.68:1 | `#8cc0ff` | 9.22:1 |

### other (folded small categories)

| Slot | Light | Contrast on light card | Dark | Contrast on dark card |
|---|---|---|---|---|
| 1 | `#9aa1ad` | 2.60:1 **below target** | `#6b7280` | 3.61:1 |

66 chart colour values measured; 17 are below the 3:1 target.
<!-- /generated:charts -->

## Do and don't

Screenshots are from a local copy of the app with demo data, at 1280x800. Each **do** image is the app as it is. Each **don't** image is the same screen altered in the browser to show the mistake; nothing in the app looks like that.

### Logo

**Do:** use `AppLogo` as it is: square, theme gradient, space around it.

![Do: header with the gradient logo](img/logo-do-light.png)

**Don't:** stretch it or flat-recolour it (see the top left corner).

![Don't: header with a stretched, flat red logo](img/logo-dont-light.png)

### Colour, light

**Do:** cards on `base-100` over the `base-200` canvas, text in `base-content`.

![Do: product cards using theme tokens, light](img/colour-do-light.png)

**Don't:** hardcode card colours; contrast drops and the theme no longer applies.

![Don't: product cards with hardcoded yellow and grey, light](img/colour-dont-light.png)

### Colour, dark

**Do:** let the dark theme supply layered greys and soft white text.

![Do: product cards using theme tokens, dark](img/colour-do-dark.png)

**Don't:** use pure black and pure white; the layers between canvas and card are lost.

![Don't: product cards in pure black and white](img/colour-dont-dark.png)

### Chart: colour only versus label

**Do:** label the slices, so each can be read without telling colours apart (left chart).

![Do: donut chart with a legend and a label on each slice](img/chart-do-light.png)

**Don't:** leave colour as the only key (left chart).

![Don't: donut chart with no legend or labels](img/chart-dont-light.png)

### Other states

The screenshots show screens with data. A screen also needs a loading state (skeleton), an empty state (a short plain message) and an error state (in `error`, with a way to retry).

## Rules for agents

Check these before you finish a UI change.

- [ ] Use tokens, not hex, `rgb()` or `oklch()` literals.
- [ ] Use scale values for spacing, type and radius; no arbitrary pixel values.
- [ ] Look at the screen in light and in dark.
- [ ] Use `AppLogo` unchanged.
- [ ] Reuse an icon from `icons`; a new one comes from `hugeicons`; icon-only controls have a name.
- [ ] Pick a palette by name and take its colours in slot order.
- [ ] Never reorder, skip or add to a palette.
- [ ] Prove contrast: read it from the tables above or `brand.tokens.json`. For a new pair, use `contrast()` from `brand-tokens.mjs` and state the number.
- [ ] Every series has a label, marker or line style besides colour.
- [ ] Loading, empty and error states exist.
- [ ] Copy is plain: no hype, no fear.
