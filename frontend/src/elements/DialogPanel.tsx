import m from "mithril";
import { $V } from "@core/values";

export const DialogPanel: m.Component<VPTypeApp.DialogAttributes> = {
    view: ({ attrs, children }) => {
        const { _screen, _index } = attrs;
        return (
            <div
                /** z-index added for expander & scroll fix clash */
                style={`z-index:${_index};`}
                class={`DialogPanel vp:modal-box ${_screen?.max ? "" : $V.sizes.dialog.widths[_screen?.size || $V.sizes.dialog.fallback]} ${_screen?.className || ""}`.trim()}
                data-dialog-mode={_screen?.mode}
                data-dialog-max={_screen?.max}
            >
                {children}
            </div>
        );
    },
};
