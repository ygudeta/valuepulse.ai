import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { CustomPanel, STANDARD_COLORS } from "@elements/ColorPicker";

/**
 * Edit colours (Tableau's "Edit Colors"): the values a chart colours by (its series, or a pie's slices) on the left,
 * a palette on the right. Click a value, click a colour; "Assign palette" colours them all in palette order; "Reset"
 * gives them back to the board's automatic colours. The choice is the board's: every chart that shows the value
 * follows it ("Cancelled" red everywhere), and it is saved with the board.
 */

/** The board's value colours as the colour store reads them (exact and lower-case keys). */
export const valueColors = (board?: VPTypeBI.BoardFull | null): Record<string, string> | undefined => {
    const vc = (board as any)?.valueColors as Record<string, string> | undefined;
    if (!vc) return undefined;
    const out: Record<string, string> = {};
    for (const [k, v] of Object.entries(vc)) {
        out[k] = v;
        out[k.toLowerCase()] = v;
    }
    return out;
};

type Item = { key: string; label: string; color: string };

/** The values a chart colours by: what its Colours section lists (series, or slices for a pie). */
export const colorItems = (widget: any): Array<Item> => {
    const series = (widget?.series ?? []) as Array<any>,
        order = (widget?._temp?.series ?? []) as Array<string>,
        list = order.length ? order.map((id) => series.find((s) => s?.id == id)).filter(Boolean) : series,
        dims = (widget?.view?.dataset?.dimensions ?? []) as Array<any>;
    return list.map((s: any) => ({
        key: String(s.name ?? s.id),
        label: String(dims.find((d) => d?.name == s.name || d?.name == s.id)?.displayName ?? s.name ?? s.id),
        color: String(s.color ?? "#999999"),
    }));
};

/** Applies colours to the board and to every chart on it that shows those values (they redraw at once). */
export const applyValueColors = (board: VPTypeBI.BoardFull, set: Record<string, string>, reset: Array<string>) => {
    const vc = { ...(((board as any).valueColors ?? {}) as Record<string, string>) };
    for (const k of reset) delete vc[k];
    Object.assign(vc, set);
    (board as any).valueColors = Object.keys(vc).length ? vc : undefined;
    const touched: Array<any> = [];
    for (const w of (board.widgets ?? []) as Array<any>) {
        let hit = false;
        for (const s of (w.series ?? []) as Array<any>) {
            const k = String(s?.name ?? s?.id ?? "");
            if (k in set) {
                s.color = set[k];
                s.rgb = $U.color.hexToRgbRaw(set[k]);
                s.custom = true;
                hit = true;
            } else if (reset.includes(k)) {
                s.custom = false;
                hit = true;
            }
        }
        hit && touched.push(w);
    }
    return touched;
};

const PALETTES: Array<{ id: string; name: () => string; colors: () => Array<string> }> = [
    { id: "board", name: () => $L.l5450, colors: () => [] },
    { id: "pulse", name: () => $L.l1198, colors: () => $U.color.palette("pulse") },
    { id: "classic", name: () => $L.l1199, colors: () => $U.color.palette("classic") },
    { id: "colorblind", name: () => $L.l1200, colors: () => $U.color.palette("colorblind") },
    { id: "standard", name: () => $L.l5452, colors: () => STANDARD_COLORS.slice(1).flat() },
];

export const BIEditColors: m.ClosureComponent<
    VPTypeApp.DialogAttributes & { board: VPTypeBI.BoardFull; widget: any; onApply: (touched: Array<any>) => void }
> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        items = colorItems(attrs.widget),
        draft: Record<string, string> = Object.fromEntries(items.map((i) => [i.key, i.color])),
        changed = new Set<string>(),
        reset = new Set<string>();
    dialog._screen.size = "medium";
    let selected = items[0]?.key ?? "",
        paletteId = "board",
        custom = false;
    const palette = () =>
            paletteId == "board" ? [...$U.color.palette(attrs.board.palette)] : (PALETTES.find((p) => p.id == paletteId)?.colors() ?? []),
        set = (key: string, hex: string) => {
            draft[key] = hex;
            changed.add(key);
            reset.delete(key);
        };
    return {
        view: () => (
            <article class="BIEditColors">
                <header>
                    <div>
                        <h3>{$L.l5453}</h3>
                        <small>{attrs.widget?.name}</small>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                {!items.length ? (
                    <p data-edit-colors-empty>{$L.l5454}</p>
                ) : (
                    <div data-edit-colors>
                        <section data-edit-values>
                            <b>{$L.l5455}</b>
                            <ul role="listbox">
                                {items.map((i) => (
                                    <li>
                                        <button
                                            type="button"
                                            role="option"
                                            aria-selected={String(selected == i.key)}
                                            onclick={() => ((selected = i.key), (custom = false))}
                                        >
                                            <span data-chip style={`background:${draft[i.key]}`} />
                                            {i.label}
                                            {changed.has(i.key) && <small>•</small>}
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        </section>
                        <section data-edit-palette>
                            <b>{$L.l5456}</b>
                            <select class="vp:select vp:select-sm" value={paletteId} onchange={(e: Event) => ((paletteId = (e.target as HTMLSelectElement).value), (custom = false))}>
                                {PALETTES.map((p) => (
                                    <option value={p.id}>{p.name()}</option>
                                ))}
                            </select>
                            {custom ? (
                                m(CustomPanel, {
                                    value: draft[selected] ?? "#4a86e8",
                                    onOk: (hex: string) => ((custom = false), set(selected, hex)),
                                    onCancel: () => (custom = false),
                                })
                            ) : (
                                <div data-edit-swatches data-many={palette().length > 12 ? "" : undefined}>
                                    {palette().map((hex) => (
                                        <button
                                            type="button"
                                            data-swatch
                                            title={hex}
                                            aria-pressed={String((draft[selected] ?? "").toLowerCase() == hex.toLowerCase())}
                                            style={`background:${hex}`}
                                            onclick={() => selected && set(selected, hex)}
                                        />
                                    ))}
                                </div>
                            )}
                            <div data-edit-actions>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-sm"
                                    data-assign-palette
                                    onclick={() => {
                                        const list = palette();
                                        items.forEach((i, n) => list.length && set(i.key, list[n % list.length]));
                                    }}
                                >
                                    {$L.l5457}
                                </button>
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (custom = true)}>
                                    <i class="vp:i-[hugeicons--add-circle]" /> {$L.l5448}
                                </button>
                            </div>
                        </section>
                    </div>
                )}
                <footer>
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm vp:btn-ghost"
                        data-reset-colors
                        onclick={() => {
                            // back to the board's automatic colours (the chart shows them after OK)
                            items.forEach((i) => (reset.add(i.key), changed.delete(i.key)));
                            const list = [...$U.color.palette(attrs.board.palette)];
                            items.forEach((i, n) => (draft[i.key] = list[n % list.length]));
                        }}
                    >
                        <i class={$A.icons.ui.reload} /> {$L.l5458}
                    </button>
                    <span data-spacer />
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => $U.dialog.close(attrs)}>
                        {$L.l080}
                    </button>
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm vp:btn-primary"
                        data-edit-colors-ok
                        onclick={() => {
                            const setNow = Object.fromEntries([...changed].map((k) => [k, draft[k]]));
                            attrs.onApply(applyValueColors(attrs.board, setNow, [...reset]));
                            $U.dialog.close(attrs);
                        }}
                    >
                        OK
                    </button>
                </footer>
            </article>
        ),
    };
};
