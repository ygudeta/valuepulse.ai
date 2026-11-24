import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface ExpanderPanel {
    className?: string;
    expanded?: boolean;
    nomax?: boolean;
    onExpand?: (isExpanded: boolean) => void;
}

export const ExpanderPanel: m.ClosureComponent<ExpanderPanel> = ({ attrs: { expanded } }) => {
    return {
        view: ({ attrs: { className = "", onExpand, nomax }, children }) => (
            <div class={`ExpanderPanel ${className}`.trim()} data-expander-full={expanded} data-expander-nomax={nomax}>
                {children}
                {m(FloatingPopper, {
                    options: { mode: "tooltip" },
                    anchor: (
                        <button
                            class="vp:btn vp:absolute vp:top-2 vp:right-2 vp:z-1 vp:btn-square vp:btn-sm"
                            onclick={() => {
                                expanded = !expanded;
                                onExpand?.(!!expanded);
                            }}
                        >
                            <i class={expanded ? $A.icons.ui.shrink : $A.icons.ui.expand} />
                        </button>
                    ),
                    content: expanded ? $L.l028 : $L.l027,
                })}
            </div>
        ),
    };
};
