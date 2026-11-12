import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { RequiredField } from "@elements/RequiredField";
import { FloatingPopper } from "@elements/FloatingPopper";

interface PanelToggle {
    title: m.Children;
    opened?: boolean;
    required?: boolean;
    description?: string;
}

export const PanelToggle: m.ClosureComponent<PanelToggle> = ({ attrs: { opened = true, description } }) => {
    return {
        view: ({ attrs: { title, required } }) => (
            <div
                class={`vp:flex vp:flex-wrap vp:items-center vp:justify-between ${opened ? "" : "vp:[&~*]:hidden!"}`.trim()}
            >
                <div>
                    <span
                        class={`vp:text-lg vp:font-extralight vp:font-stretch-ultra-condensed ${opened ? "vp:text-info" : "vp:text-info/60"}`}
                    >
                        {title}
                    </span>{" "}
                    {required && m(RequiredField)}
                </div>
                {m(FloatingPopper, {
                    options: { mode: "tooltip" },
                    anchor: (
                        <button class={`vp:btn vp:btn-soft vp:btn-xs vp:btn-info`} onclick={() => (opened = !opened)}>
                            <i class={opened ? $A.icons.ui.chevronUp : $A.icons.ui.chevronDown} />
                        </button>
                    ),
                    content: opened ? $L.l489 : $L.l488,
                })}
                {description && <small class="vp:w-full vp:text-xs vp:opacity-60">{description}</small>}
            </div>
        ),
    };
};
