import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface CopyText {
    value?: string;
    className?: string;
}

export const CopyText: m.ClosureComponent<CopyText> = () => {
    let copied = false;
    {
        return {
            view: ({ attrs: { value = "", className = "" } }) =>
                m(FloatingPopper, {
                    options: { mode: "tooltip" },
                    anchor: (
                        <button
                            data-copy-text
                            class={`vp:btn vp:btn-square vp:btn-ghost vp:btn-sm ${className}`.trim()}
                            onclick={async () => {
                                try {
                                    await navigator.clipboard.writeText(value);
                                    copied = true;
                                    m.redraw();
                                    setTimeout(() => {
                                        copied = false;
                                        m.redraw();
                                    }, 2000);
                                } catch (error) {
                                    error;
                                }
                            }}
                        >
                            <i class={copied ? $A.icons.ui.checkSquare : $A.icons.ui.copy} />
                        </button>
                    ),
                    content: copied ? $L.l590 : $L.l589,
                }),
        };
    }
};
