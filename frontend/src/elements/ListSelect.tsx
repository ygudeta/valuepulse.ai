import m from "mithril";
import { FloatingPopper } from "@elements/FloatingPopper";
import { $L } from "@core/locales";

interface ListSelect {
    state: VPTypeApp.ArchetypeState<any, true>;
    item?: VPTypeEntities.Basic; //For single selection
    className?: string;
}

export const ListSelect: m.Component<ListSelect> = {
    view: ({ attrs: { state, item, className } }) => {
        const attributes = {
            type: "checkbox",
            class: `vp:checkbox vp:checked:checkbox-primary vp:cursor-default ${className || ""}`.trim(),
            onclick: (event: Event) => event.stopPropagation(),
        };
        if (item) {
            const isSelected = state.selection?.set.has(item.id);
            return m(FloatingPopper, {
                options: { mode: "tooltip", placement: "left" },
                anchor: (
                    <input
                        {...attributes}
                        checked={isSelected}
                        onchange={() => state.selection?.set[isSelected ? "delete" : "add"](item.id)}
                    />
                ),
                content: isSelected ? $L.l119 : $L.l118,
            });
        } else {
            const selections = state.selection?.get();
            return m(FloatingPopper, {
                options: { mode: "tooltip", placement: "left" },
                anchor: (
                    <input
                        {...attributes}
                        checked={selections?.all}
                        indeterminate={selections?.odd}
                        onchange={() => (selections?.any ? state.selection?.set.clear() : state.selection?.all())}
                    />
                ),
                content: selections?.any ? $L.l115 : $L.l114,
            });
        }
    },
};
