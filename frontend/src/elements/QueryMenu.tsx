import m from "mithril";
import { $U } from "@core/utilities";

interface QueryMenu {
    state: VPTypeApp.ArchetypeState<any, true>;
    field: string;
    value: any;
    title: string;
    mode?: "physical" | "virtual";
    params?: Record<string, any>;
}

export const QueryMenu: m.Component<QueryMenu> = {
    view: ({ attrs: { state, field, value, title, params = {}, mode = "physical" } }) => {
        const isVirtual = mode == "virtual";
        return (
            <li>
                {m(
                    m.route.Link,
                    {
                        "data-menu-active": state.params[field] == value,
                        href: isVirtual ? "" : $U.routes.patch({ ...state.params, [field]: value, ...params }),
                        onclick:
                            isVirtual &&
                            ((event: Event) => {
                                event.preventDefault();
                                $U.routes.virtual(state, { [field]: value });
                            }),
                    },
                    title,
                )}
            </li>
        );
    },
};
