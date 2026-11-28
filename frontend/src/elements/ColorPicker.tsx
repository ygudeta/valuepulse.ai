import m from "mithril";
import { $L } from "@core/locales";
import { FloatingPopper } from "@elements/FloatingPopper";

/**
 * Colour picker in the Google Docs manner: the board's own palette, a grid of standard colours (greys, brights and
 * their tints and shades), your custom colours, ＋ for a custom colour (shade square, hue, Hex and R/G/B, Cancel/OK)
 * and an eyedropper (where the browser has one). Replaces the browser's bare <input type="color">.
 */

const ROWS: Array<Array<string>> = [
    ["#000000", "#434343", "#666666", "#999999", "#b7b7b7", "#cccccc", "#d9d9d9", "#efefef", "#f3f3f3", "#ffffff"],
    ["#980000", "#ff0000", "#ff9900", "#ffff00", "#00ff00", "#00ffff", "#4a86e8", "#0000ff", "#9900ff", "#ff00ff"],
    ["#e6b8af", "#f4cccc", "#fce5cd", "#fff2cc", "#d9ead3", "#d0e0e3", "#c9daf8", "#cfe2f3", "#d9d2e9", "#ead1dc"],
    ["#dd7e6b", "#ea9999", "#f9cb9c", "#ffe599", "#b6d7a8", "#a2c4c9", "#a4c2f4", "#9fc5e8", "#b4a7d6", "#d5a6bd"],
    ["#cc4125", "#e06666", "#f6b26b", "#ffd966", "#93c47d", "#76a5af", "#6d9eeb", "#6fa8dc", "#8e7cc3", "#c27ba0"],
    ["#a61c00", "#cc0000", "#e69138", "#f1c232", "#6aa84f", "#45818e", "#3c78d8", "#3d85c6", "#674ea7", "#a64d79"],
    ["#85200c", "#990000", "#b45f06", "#bf9000", "#38761d", "#134f5c", "#1155cc", "#0b5394", "#351c75", "#741b47"],
    ["#5b0f00", "#660000", "#783f04", "#7f6000", "#274e13", "#0c343d", "#1c4587", "#073763", "#20124d", "#4c1130"],
];
export const STANDARD_COLORS = ROWS;

const CUSTOM_KEY = "vp_custom_colors";
export const customColors = (): Array<string> => {
    try {
        const list = JSON.parse(localStorage.getItem(CUSTOM_KEY) || "[]");
        return Array.isArray(list) ? list.filter((x) => /^#[0-9a-f]{6}$/i.test(x)).slice(0, 10) : [];
    } catch {
        return [];
    }
};
const rememberCustom = (hex: string) => {
    try {
        localStorage.setItem(CUSTOM_KEY, JSON.stringify([hex, ...customColors().filter((x) => x != hex)].slice(0, 10)));
    } catch {}
};

/* ---------------------------------------------------------------- colour maths */

export const normalizeHex = (v: string): string | null => {
    let h = (v || "").trim().replace(/^#/, "");
    if (/^[0-9a-f]{3}$/i.test(h)) h = h.split("").map((c) => c + c).join("");
    return /^[0-9a-f]{6}$/i.test(h) ? `#${h.toLowerCase()}` : null;
};
export const hexToRgb = (hex: string) => {
    const h = normalizeHex(hex) ?? "#000000";
    return [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16)) as [number, number, number];
};
export const rgbToHex = (r: number, g: number, b: number) =>
    "#" + [r, g, b].map((x) => Math.max(0, Math.min(255, Math.round(x))).toString(16).padStart(2, "0")).join("");
export const rgbToHsv = (r: number, g: number, b: number) => {
    r /= 255; g /= 255; b /= 255;
    const max = Math.max(r, g, b), min = Math.min(r, g, b), d = max - min;
    let h = 0;
    if (d) h = max == r ? ((g - b) / d) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
    return [(h * 60 + 360) % 360, max ? d / max : 0, max] as [number, number, number];
};
export const hsvToRgb = (h: number, s: number, v: number) => {
    const f = (n: number) => {
        const k = (n + h / 60) % 6;
        return v - v * s * Math.max(0, Math.min(k, 4 - k, 1));
    };
    return [f(5) * 255, f(3) * 255, f(1) * 255] as [number, number, number];
};

/* ---------------------------------------------------------------- the custom colour panel */

export const CustomPanel: m.ClosureComponent<{ value: string; onOk: (hex: string) => void; onCancel: () => void }> = ({ attrs }) => {
    let [h, s, v] = rgbToHsv(...hexToRgb(attrs.value || "#4a86e8")),
        hexText = normalizeHex(attrs.value) ?? "#4a86e8";
    const hex = () => rgbToHex(...hsvToRgb(h, s, v)),
        sync = () => (hexText = hex()),
        setRgb = (r: number, g: number, b: number) => {
            [h, s, v] = rgbToHsv(r, g, b);
            sync();
        },
        drag = (box: HTMLElement, e: PointerEvent) => {
            const move = (ev: PointerEvent) => {
                const r = box.getBoundingClientRect();
                s = Math.max(0, Math.min(1, (ev.clientX - r.left) / r.width));
                v = Math.max(0, Math.min(1, 1 - (ev.clientY - r.top) / r.height));
                sync();
                m.redraw();
            };
            move(e);
            const up = () => (window.removeEventListener("pointermove", move), window.removeEventListener("pointerup", up));
            window.addEventListener("pointermove", move);
            window.addEventListener("pointerup", up);
        };
    return {
        view: () => {
            const [r, g, b] = hsvToRgb(h, s, v).map(Math.round),
                current = hex();
            return (
                <div data-color-custom onclick={(e: Event) => e.stopPropagation()}>
                    <div
                        data-sv
                        style={`background-color:hsl(${h} 100% 50%)`}
                        onpointerdown={(e: PointerEvent) => drag(e.currentTarget as HTMLElement, e)}
                    >
                        <i style={`left:${s * 100}%;top:${(1 - v) * 100}%;background:${current}`} />
                    </div>
                    <div data-color-row>
                        <span data-preview style={`background:${current}`} />
                        {"EyeDropper" in window && (
                            <button
                                type="button"
                                title={$L.l5449}
                                data-eyedropper
                                onclick={async () => {
                                    try {
                                        const res = await new (window as any).EyeDropper().open();
                                        const n = normalizeHex(res?.sRGBHex);
                                        if (n) setRgb(...hexToRgb(n));
                                        m.redraw();
                                    } catch {}
                                }}
                            >
                                <i class="vp:i-[hugeicons--color-picker]" />
                            </button>
                        )}
                        <input
                            type="range"
                            data-hue
                            min="0"
                            max="360"
                            step="1"
                            value={h}
                            oninput={(e: Event) => ((h = Number((e.target as HTMLInputElement).value)), sync())}
                        />
                    </div>
                    <div data-color-fields>
                        <label data-hex>
                            <span>Hex</span>
                            <input
                                value={hexText}
                                oninput={(e: Event) => {
                                    hexText = (e.target as HTMLInputElement).value;
                                    const n = normalizeHex(hexText);
                                    if (n) [h, s, v] = rgbToHsv(...hexToRgb(n));
                                }}
                            />
                        </label>
                        {(["R", "G", "B"] as const).map((k, i) => (
                            <label>
                                <span>{k}</span>
                                <input
                                    type="number"
                                    min="0"
                                    max="255"
                                    value={[r, g, b][i]}
                                    oninput={(e: Event) => {
                                        const n = Math.max(0, Math.min(255, Number((e.target as HTMLInputElement).value) || 0));
                                        const rgb: [number, number, number] = [r, g, b];
                                        rgb[i] = n;
                                        setRgb(...rgb);
                                    }}
                                />
                            </label>
                        ))}
                    </div>
                    <footer>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={attrs.onCancel}>
                            {$L.l080}
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:btn-sm vp:btn-primary"
                            data-color-ok
                            onclick={() => {
                                rememberCustom(current);
                                attrs.onOk(current);
                            }}
                        >
                            OK
                        </button>
                    </footer>
                </div>
            );
        },
    };
};

/* ---------------------------------------------------------------- the panel: swatches or custom */

export const ColorPanel: m.ClosureComponent<{ value: string; palette?: Array<string>; onChange: (hex: string) => void; close?: () => void }> = () => {
    let custom = false;
    return {
        view: ({ attrs }) => {
            const value = (normalizeHex(attrs.value) ?? attrs.value ?? "").toLowerCase(),
                pick = (hex: string) => {
                    attrs.onChange(hex);
                    attrs.close?.();
                    // the popover closes on the next frame: draw again once it has
                    setTimeout(m.redraw, 60);
                },
                swatch = (hex: string) => (
                    <button
                        type="button"
                        data-swatch
                        title={hex}
                        aria-label={hex}
                        aria-pressed={hex.toLowerCase() == value ? "true" : "false"}
                        style={`background:${hex}`}
                        onclick={() => pick(hex)}
                    />
                );
            if (custom)
                return m(CustomPanel, {
                    value,
                    onOk: (hex) => ((custom = false), pick(hex)),
                    onCancel: () => (custom = false),
                });
            const mine = customColors();
            return (
                <div data-color-panel onclick={(e: Event) => e.stopPropagation()}>
                    {!!attrs.palette?.length && [
                        <small>{$L.l5450}</small>,
                        <div data-swatches>{attrs.palette.slice(0, 10).map(swatch)}</div>,
                    ]}
                    <div data-swatch-grid>{ROWS.map((row) => row.map(swatch))}</div>
                    <small>{$L.l5448}</small>
                    <div data-swatches data-custom-row>
                        {mine.map(swatch)}
                        <button type="button" data-add-custom title={$L.l5451} onclick={() => (custom = true)}>
                            <i class="vp:i-[hugeicons--add-circle]" />
                        </button>
                        {"EyeDropper" in window && (
                            <button
                                type="button"
                                data-add-custom
                                title={$L.l5449}
                                onclick={async () => {
                                    try {
                                        const res = await new (window as any).EyeDropper().open();
                                        const n = normalizeHex(res?.sRGBHex);
                                        if (n) (rememberCustom(n), pick(n));
                                    } catch {}
                                }}
                            >
                                <i class="vp:i-[hugeicons--color-picker]" />
                            </button>
                        )}
                    </div>
                </div>
            );
        },
    };
};

/** A colour swatch button that opens the panel. */
export const ColorPicker: m.Component<{ value: string; palette?: Array<string>; onChange: (hex: string) => void; title?: string; label?: string }> = {
    view: ({ attrs }) =>
        m(FloatingPopper, {
            options: { arrow: false, placement: "bottom-start" },
            anchor: (
                <button type="button" data-color-picker title={attrs.title ?? attrs.value} style={`--color:${attrs.value}`}>
                    <span data-color-dot />
                    {attrs.label}
                </button>
            ),
            content: (close: () => void) => m(ColorPanel, { value: attrs.value, palette: attrs.palette, onChange: attrs.onChange, close }),
        }),
};
