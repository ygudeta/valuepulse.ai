import m from "mithril";
import { $L } from "@core/locales";
import { FloatingPopper } from "@elements/FloatingPopper";

export const RequiredField: m.Component = {
    view: () =>
        m(FloatingPopper, {
            onbeforeupdate: () => false,
            options: { mode: "tooltip" },
            anchor: <i class="RequiredField" />,
            content: $L.l075,
        }),
};
