import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSearch } from "@elements/ListSearch";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { DialogControls } from "@elements/DialogControls";
import { SkeletonProfiles } from "@elements/SkeletonProfiles";

const sections = [
    {
        title: $L.l006,
        from: "product",
        state: $U.http.collection({ path: $V.api.endpoints.products.collection }),
        allowed: () => $U.auth.can($A.permissions.productsList, $A.scopes.products),
    },
    {
        title: $L.l614,
        from: "biboard",
        state: $U.http.collection({ path: $V.api.endpoints.bi.collection }),
        allowed: () => $U.auth.can($A.permissions.biBoardsList, $A.scopes.bi),
    },
    {
        title: $L.l149,
        from: "query",
        state: $U.http.collection({ path: $V.api.endpoints.explorer.collection }),
        allowed: () => $U.auth.can($A.permissions.queriesList, $A.scopes.explorer),
    },
    {
        title: $L.l014,
        from: "workflow",
        state: $U.http.collection({ path: $V.api.endpoints.workflows.collection }),
        allowed: () => $U.auth.can($A.permissions.workflowsList, $A.scopes.workflows),
    },
    {
        title: $L.l018,
        from: "thread",
        state: $U.http.collection({ path: $V.api.endpoints.threads.collection }),
        allowed: () => $U.auth.can($A.permissions.threadsList, $A.scopes.threads),
    },
    {
        title: $L.l613,
        from: "repository",
        state: $U.http.collection({ path: $V.api.endpoints.repository.collection, params: { deep: false } }),
        allowed: () => $U.auth.can($A.permissions.repositoriesList, $A.scopes.repositories),
    },
];

let section = undefined as
    | undefined
    | {
          title: string;
          from: string;
          state: VPTypeApp.ArchetypeState<any, true>;
          allowed: () => boolean;
      };

export const QuickSearch: m.ClosureComponent = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        sectionsAllowed = sections.filter(({ allowed }) => allowed());
    dialog._screen.size = "small";
    section || (section = sectionsAllowed[0]);
    section && (section.state.touched || section.state.get({}));
    return {
        view: () => {
            if (!section) {
                return (
                    <article class="QuickSearch">
                        <header>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l469}</h3>
                            {m(DialogControls, { dialog: attrs })}
                        </header>
                        <section>
                            <p class="vp:grid vp:place-items-center vp:pt-4 vp:opacity-50">{$L.l699}</p>
                        </section>
                    </article>
                );
            }
            const state = section.state,
                list = state.data,
                from = section.from;
            section;
            return (
                <article class="QuickSearch" key={from}>
                    <header>
                        <div class="vp:join vp:w-full">
                            {m(ListSearch, {
                                state,
                                mode: "virtual",
                                placeholder: $L.l469,
                                className: "vp:grow vp:join-item",
                                onMount: (input) => input.focus(),
                            })}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        class="vp:btn vp:join-item vp:border-base-content/22 vp:px-2 vp:font-normal vp:opacity-80"
                                        onclick={() => $U.dialog.close(props)}
                                    >
                                        esc
                                    </button>
                                ),
                                content: $L.l029,
                            })}
                        </div>
                        <div data-search-sections>
                            {sectionsAllowed.map((item) => (
                                <button
                                    onclick={(event: Event) => {
                                        section = item;
                                        item.state.touched || item.state.get();
                                        (event.target as HTMLElement)
                                            .closest("header")
                                            ?.querySelector("input")
                                            ?.focus();
                                    }}
                                    data-active={item.from == from}
                                >
                                    {item.title}
                                </button>
                            ))}
                        </div>
                    </header>
                    <section class="vp:sh-record-grid vp:max-h-96">
                        {!state.touched
                            ? m(SkeletonProfiles, { onbeforeupdate: () => false })
                            : !list?.length
                              ? m(NoData, { state, className: "vp:pt-6 vp:max-w-72!" })
                              : list.map((entity) =>
                                    m(EntityProfile, {
                                        source: { from: from as any, entity },
                                        profile: { onclick: () => $U.dialog.close(props) },
                                    }),
                                )}
                    </section>
                </article>
            );
        },
    };
};

const props = { _screen: { id: $U.random.id() } };
(QuickSearch as any)._id = props._screen.id;

export const useCtrlKQuickSearch = () =>
    $U.events.set(["keydown"], $V.events, (incident) => {
        const event = incident as KeyboardEvent;
        if (event.ctrlKey && event.key === "k") {
            incident.preventDefault();
            $V.dialogs.list.has(props._screen.id) ? $U.dialog.close(props) : $U.dialog.open<any>(QuickSearch, props);
        }
    });
