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
    /** Keep it open and hide the toggle (e.g. a required section that is still empty, so its Add button shows) */
    lockOpen?: boolean;
}

export const PanelToggle: m.ClosureComponent<PanelToggle> = ({ attrs: { opened = true, description } }) => {
    return {
        view: ({ attrs: { title, required, lockOpen } }) => (
            <div
                class={`vp:flex vp:flex-wrap vp:items-center vp:justify-between ${opened || lockOpen ? "" : "vp:[&~*]:hidden!"}`.trim()}
            >
                <div>
                    <span
                        class={`vp:text-lg vp:font-extralight vp:font-stretch-ultra-condensed ${opened || lockOpen ? "vp:text-info" : "vp:text-info/60"}`}
                    >
                        {title}
                    </span>{" "}
                    {required && m(RequiredField)}
                </div>
                {!lockOpen &&
                    m(FloatingPopper, {
                        options: { mode: "tooltip" },
                        anchor: (
                            <button
                                class={`vp:btn vp:btn-soft vp:btn-info vp:btn-xs`}
                                onclick={() => (opened = !opened)}
                            >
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
