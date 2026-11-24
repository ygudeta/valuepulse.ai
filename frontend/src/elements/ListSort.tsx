import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { QueryMenu } from "@elements/QueryMenu";

interface ListSort {
    state: VPTypeApp.ArchetypeState<any, true>;
    options?: Array<{ value: string; title: string }>;
    className?: string;
}

export const ListSort: m.Component<ListSort> = {
    view: ({ attrs: { state, options, className = "" } }) => {
        const params = state.params,
            skip0 = { skip: 0 };
        return m(FloatingPopper, {
            options: { trigger: "hover", placement: "bottom-end" },
            anchor: (
                <button
                    class={`vp:btn vp:join-item vp:btn-square ${params.sort || params.order ? "vp:animate-pulse vp:text-primary" : ""} ${className}`.trim()}
                >
                    <i class={$A.icons.ui.sort} />
                </button>
            ),
            content: (
                <ul class="vp:sh-menu vp:text-smx">
                    <li data-menu-title>{$L.l420}</li>
                    {options?.map(({ value, title }) =>
                        m(QueryMenu, { state, params: skip0, field: "sort", value, title }),
                    )}
                    <li data-menu-title>{$L.l365}</li>
                    {/** Ascending */}
                    {m(QueryMenu, { state, params: skip0, field: "order", value: "ascending", title: $L.l476 })}
                    {/** Descending */}
                    {m(QueryMenu, { state, params: skip0, field: "order", value: "descending", title: $L.l477 })}
                    {/** Reset */}
                    <li class="vp:-mx-2!"></li>
                    <li>
                        {m(
                            m.route.Link,
                            {
                                href: $U.routes.patch({ ...params, ...skip0 }, ["sort", "order"]),
                            },
                            <i class={`${$A.icons.ui.reload} vp:text-xs!`} />,
                            $L.l495,
                        )}
                    </li>
                </ul>
            ),
        });
    },
};
