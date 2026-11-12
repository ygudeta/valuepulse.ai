import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

/** The board's chart palette: validated sets, shown as swatches in the current mode. */
const PALETTES = [
    { id: "pulse", name: () => $L.l1198 },
    { id: "classic", name: () => $L.l1199 },
    { id: "colorblind", name: () => $L.l1200 },
];

const Swatches = (id: string) => (
    <span data-palette-swatches>
        {$U.color.palette(id).map((hex) => (
            <i style={`background:${hex}`} />
        ))}
    </span>
);

export const BIPalettePicker: m.Component<{ board: VPTypeBI.BoardFull; onChange?: () => void }> = {
    view: ({ attrs: { board, onChange } }) => {
        const current = board.palette || "pulse";
        return m(FloatingPopper, {
            options: { placement: "bottom-start" },
            anchor: (
                <button type="button" class="BIPaletteButton vp:btn vp:btn-sm" title={$L.l1197}>
                    {Swatches(current)}
                    <i class={$A.icons.ui.chevronDown} />
                </button>
            ),
            content: (close: () => void) => (
                <div class="BIPalettePanel">
                    <b>{$L.l1197}</b>
                    <ul>
                        {PALETTES.map((p) => (
                            <li>
                                <button
                                    type="button"
                                    data-active={p.id == current ? "true" : "false"}
                                    onclick={() => {
                                        board.palette = p.id == "pulse" ? undefined : p.id;
                                        onChange?.();
                                        close();
                                    }}
                                >
                                    <span>{p.name()}</span>
                                    {Swatches(p.id)}
                                    {p.id == current && <i class="vp:i-[hugeicons--tick-02]" />}
                                </button>
                            </li>
                        ))}
                    </ul>
                    <small>{$L.l1201}</small>
                </div>
            ),
        });
    },
};
