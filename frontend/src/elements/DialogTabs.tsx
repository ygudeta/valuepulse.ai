import { $V } from "@core/values";
import m from "mithril";

export interface DialogTabs {
    dialog: Required<VPTypeApp.DialogAttributes> & { tab?: string };
    current: {
        component: null | m.ComponentTypes<any>;
        state: null | VPTypeApp.ArchetypeStateAny;
        extras?: null | {
            [key: string]: VPTypeApp.ArchetypeStateAny;
        };
    };
    sections: {
        [key: string]: {
            label: string;
            component: m.ComponentTypes<any>;
            state: VPTypeApp.ArchetypeStateAny;
            icon?: string;
            fallback?: boolean;
            allowed?: boolean;
            size?: VPTypeEnums.WidthNamed;
            extras?: m.Attributes;
        };
    };
    className?: string;
}

export const DialogTabs: m.ClosureComponent<DialogTabs> = ({ attrs: { dialog, current, sections } }) => {
    const filtered = Object.entries(sections).filter(([_, { allowed }]) => allowed),
        fallback = filtered.find(([_, { fallback }]) => fallback) || filtered[0],
        initial = filtered.find(([key]) => key == dialog.tab) || fallback,
        setTab = ([key, { state, component, extras, size }]: (typeof filtered)[number]) => {
            current.component = component;
            current.extras = extras;
            current.state = state;
            dialog.tab = key;
            dialog._screen.size = size || $V.sizes.dialog.fallback;
        };
    /** Initialize Tab with fallback parameters. */
    initial && setTab(initial);
    return {
        view: ({ attrs: { className = "" } }) => (
            <fieldset class={`DialogTabs ${className}`.trim()} disabled={dialog._status?.busy}>
                {filtered.map((section) => {
                    const [key, { icon, label }] = section;
                    return (
                        <button data-tab-active={key == dialog.tab} onclick={() => setTab(section)}>
                            {icon && <i class={icon} />}
                            {label}
                        </button>
                    );
                })}
            </fieldset>
        ),
    };
};
