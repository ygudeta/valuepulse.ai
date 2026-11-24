import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface ListSearch {
    state: VPTypeApp.ArchetypeState<any, true>;
    mode?: "physical" | "virtual";
    /** Delegate state actions (busy...)*/
    delegate?: boolean;
    placeholder?: string;
    onMount?: (element: HTMLInputElement) => void;
    className?: string;
}

export const ListSearch: m.Component<ListSearch> = {
    view: ({ attrs: { state, className = "", mode = "physical", placeholder = $L.l097, delegate, onMount } }) => {
        const params = state.params,
            isVirtual = mode == "virtual",
            search = () => {
                state.xhr?.abort();
                isVirtual
                    ? (state.params[$V.parameters.queries.skip] = $V.sizes.collection.skip,
                      state.get({ drop: true, delegate, except: ["search"] }))
                    : m.route.set($U.routes.patch({ ...params, skip: 0 }));
            };
        return (
            <label class={`ListSearch vp:input ${className}`.trim()}>
                <i class={state.loading ? $A.icons.ui.spinnerRing : $A.icons.ui.searchLens} />
                <input
                    type="text"
                    placeholder={placeholder}
                    value={params.search}
                    oninput={(event: Event) => {
                        params.search = (event.target as HTMLInputElement).value.trim();
                        search();
                    }}
                    oncreate={({ dom }) => onMount?.(dom as HTMLInputElement)}
                />
                {params?.search ? (
                    m(FloatingPopper, {
                        options: { mode: "tooltip" },
                        anchor: (
                            <button
                                class={$A.icons.ui.cancelX}
                                onclick={() => {
                                    delete params?.search;
                                    isVirtual || delete $V.routes.resolved.args.search;
                                    search();
                                }}
                            />
                        ),
                        content: $L.l098,
                    })
                ) : (
                    <i class={`${$A.icons.ui.circle} vp:opacity-0`} />
                )}
            </label>
        );
    },
};
