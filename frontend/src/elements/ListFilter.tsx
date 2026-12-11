import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FormChecks } from "@elements/FormChecks";
import { EntityFilter } from "@elements/EntityFilter";
import { FloatingPopper } from "@elements/FloatingPopper";

interface ListFilter {
    state: VPTypeApp.ArchetypeState<any, true>;
    options: Array<{ field: string; allowed?: () => boolean; [key: string]: any }>;
    className?: string;
}

export const ListFilter: m.ClosureComponent<ListFilter> = ({ attrs: { state, options } }) => {
    const status = { busy: false },
        params = state.params,
        filter = $U.routes.filter(params, options);
    return {
        view: ({ attrs: { className = "" } }) => {
            const allowedFilters = options.filter(({ allowed }) => allowed?.());
            return (
                !!allowedFilters.length &&
                m(FloatingPopper, {
                    anchor: (
                        <button
                            class={`vp:btn vp:join-item vp:btn-square ${filter.isFiltered() ? "vp:animate-pulse vp:text-primary" : ""} ${className}`.trim()}
                        >
                            <i class={$A.icons.ui.filter} />
                        </button>
                    ),
                    items: [
                        { id: "1", mode: "tooltip", content: $L.l113 },
                        {
                            id: "2",
                            placement: "bottom-end",
                            //opened: true,
                            content: (
                                <fieldset disabled={state.loading} class="vp:sh-form-filter">
                                    <section>
                                        {allowedFilters.map((option) => {
                                            /** Entity */
                                            if ("pick" in option) return m(EntityFilter, option as any);
                                            /** Checks */
                                            option.className = "vp:[&>div]:grid";
                                            return m(FormChecks, option);
                                        })}
                                    </section>
                                    <footer>
                                        <button class="vp:btn vp:btn-sm" onclick={filter.reload}>
                                            <i class={$A.icons.ui.reload} />
                                            {$L.l495}
                                        </button>
                                        <button
                                            class="vp:btn vp:border-primary/13 vp:btn-soft vp:btn-sm vp:btn-primary"
                                            onclick={filter.apply}
                                        >
                                            <i
                                                class={status.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.checkSquare}
                                            />
                                            {$L.l419}
                                        </button>
                                    </footer>
                                </fieldset>
                            ),
                        },
                    ],
                })
            );
        },
    };
};
