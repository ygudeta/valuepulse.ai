import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSort } from "@elements/ListSort";
import { ListSearch } from "@elements/ListSearch";
import { ListFilter } from "@elements/ListFilter";
import { PageWrapper } from "@elements/PageWrapper";
import { SkeletonTable } from "@elements/SkeletonTable";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";
import { AIComponentProfile } from "@modules/aimodels/AIComponentProfile";
import { AIModelUpdate } from "./AIModelUpdate";

export const AIModelsPage: m.ClosureComponent = () => {
    let componentFallback = undefined as undefined | VPTypeAIModels.Component;
    const typesList: Array<{ id: string; name: string }> = [],
        tiersList: Array<{ id: string; name: string }> = [],
        sectionsList: Array<{ id: string; name: string; _expanded: boolean }> = [],
        providersList: Array<{ id: string; name: string; image?: string | null }> = [],
        componentsState = $U.http.collection<VPTypeAIModels.Component>({
            path: $V.api.endpoints.aimodels.components,
            route: $V.routes.list.aimodels,
            params: $V.routes.resolved.args,
        }),
        providersState = $U.http.collection<VPTypeAIModels.Provider>({
            path: $V.api.endpoints.aimodels.providers,
        }),
        getFreshList = () =>
            componentsState.get({ drop: true }).then((components) => {
                const fallbackIndex = components.findIndex(({ isFallback }) => isFallback);
                fallbackIndex >= 0 && (componentFallback = components.splice(fallbackIndex, 1)[0]);
                components.forEach(({ section, type, tier }) => {
                    sectionsList.some(({ id }) => id == section.key) ||
                        sectionsList.push({ id: section.key, name: section.label, _expanded: true });
                    tiersList.some(({ id }) => id == tier.key) ||
                        tiersList.push({ id: tier.key, name: tier.label + " - " + tier.info });
                    typesList.some(({ id }) => id == type) || typesList.push({ id: type, name: type });
                });
                sectionsList.sort((a, b) => a.name.localeCompare(b.name));
                tiersList.sort((a, b) => a.name.localeCompare(b.name));
            }),
        setFallback = (entity: VPTypeAIModels.Component) =>
            $U.http
                .query({
                    method: "DELETE",
                    url: $V.api.endpoints.aimodels.components,
                    params: { id: entity.id },
                })
                .then(() => {
                    $U.toast.open({
                        type: "success",
                        message: entity.name + " : " + $L.l106,
                    });
                    getFreshList?.();
                }),
        filterOptions = [
            {
                field: "type",
                title: $L.l708,
                options: typesList,
                allowed: () => true,
            },
            {
                field: "section",
                title: $L.l701,
                options: sectionsList,
                allowed: () => true,
            },
            {
                field: "tier",
                title: $L.l702,
                options: tiersList,
                allowed: () => true,
            },
            {
                field: "provider",
                title: $L.l700,
                options: providersList,
                allowed: () => true,
            },
        ];
    getFreshList();
    providersState
        .get()
        .then((platforms) => platforms.map(({ id, name, image }) => providersList.push({ id, name, image })));
    return {
        view: () => {
            const canEdit = $U.auth.can($A.permissions.aimodelUpdate, $A.scopes.aimodels);
            return m(
                PageWrapper,
                { className: "AIModelsPage" },
                <section class="vp:sh-container-md" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header">
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.brain} />
                            {$L.l034}
                        </b>
                        {/** Search */}
                        {m(ListSearch, { state: componentsState })}
                        {/** Tools */}
                        <div data-pageheader-tools>
                            {/** Filter & Sort */}
                            <div class="vp:join vp:opacity-80">
                                {/** Filter */}
                                {m(ListFilter, { state: componentsState, options: filterOptions })}
                                {/** Sort */}
                                {m(ListSort, {
                                    state: componentsState,
                                    options: [
                                        { value: "name", title: $L.l064 }, //Name
                                        { value: "tier", title: $L.l705 }, //Tier
                                        { value: "type", title: $L.l085 }, //Type
                                    ],
                                })}
                            </div>
                            {/** Fallback */}
                            {canEdit && (
                                <div class="vp:join">
                                    <button
                                        disabled={!componentFallback}
                                        class="vp:btn vp:join-item vp:btn-info"
                                        onclick={() =>
                                            componentFallback &&
                                            $U.dialog.open(AIModelUpdate, {
                                                fallback: true,
                                                callback: getFreshList,
                                                entity: componentFallback,
                                            })
                                        }
                                    >
                                        <i class={$A.icons.ui.brain} />
                                        {$L.l719}
                                    </button>
                                    {m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: (
                                            <button
                                                disabled={!componentFallback}
                                                class="vp:btn vp:join-item vp:btn-square vp:btn-primary"
                                            >
                                                <i class={$A.icons.ui.checkCircle} />
                                            </button>
                                        ),
                                        content: $L.l720,
                                    })}
                                </div>
                            )}
                        </div>
                    </div>
                    {!componentsState.touched ? (
                        /** Skeleton List */
                        m(SkeletonTable)
                    ) : !componentsState.data?.length ? (
                        /** No Data */
                        m(NoData, { state: componentsState })
                    ) : (
                        /** Page Items */
                        <div class="vp:sh-list-table">
                            <table class="vp:table" data-components-list>
                                {sectionsList.map((section, indexSection) => {
                                    const components = componentsState.data?.filter(
                                        ({ section: { key } }) => key == section.id,
                                    );
                                    return (
                                        <>
                                            <thead>
                                                <tr>
                                                    <th colspan={canEdit ? 4 : 3}>{section.name}</th>
                                                    <td>
                                                        {/** Expand / Collapse */}
                                                        {m(FloatingPopper, {
                                                            options: { mode: "tooltip" },
                                                            anchor: (
                                                                <button
                                                                    class="vp:btn vp:btn-square vp:btn-sm"
                                                                    onclick={() =>
                                                                        (section._expanded = !section._expanded)
                                                                    }
                                                                >
                                                                    <i
                                                                        class={
                                                                            section._expanded
                                                                                ? $A.icons.ui.chevronUp
                                                                                : $A.icons.ui.chevronDown
                                                                        }
                                                                    />
                                                                </button>
                                                            ),
                                                            content: section._expanded ? $L.l489 : $L.l488,
                                                        })}
                                                    </td>
                                                </tr>
                                            </thead>
                                            {section._expanded && (
                                                <tbody>
                                                    <tr data-component-header data-no-details>
                                                        <td>{$L.l102}</td>
                                                        <td>{$L.l706}</td>
                                                        <td>{$L.l616}</td>
                                                        <td>{$L.l707}</td>
                                                        {canEdit && <td>{$L.l044}</td>}
                                                    </tr>
                                                    {components?.map((component, indexComponent) => {
                                                        const model = component.model,
                                                            provider = component.provider;
                                                        return (
                                                            <tr data-no-details>
                                                                <td>
                                                                    {indexSection + 1}.{indexComponent + 1}
                                                                </td>
                                                                <td>
                                                                    {m(AIComponentProfile, {
                                                                        entity: component,
                                                                        profile: { bold: true },
                                                                    })}
                                                                </td>
                                                                <td>
                                                                    <div class="vp:sh-row-profile">
                                                                        {model ? (
                                                                            <>
                                                                                {m(EntityAvatar, {
                                                                                    src: model.image || provider?.image,
                                                                                    border: true,
                                                                                    symbol: $A.icons.ui.brain,
                                                                                    opacity: "0%",
                                                                                })}
                                                                                <div>
                                                                                    <p>
                                                                                        <span>{model.name}</span>
                                                                                    </p>
                                                                                    <small>{provider?.name}</small>
                                                                                </div>
                                                                            </>
                                                                        ) : (
                                                                            <>
                                                                                {m(EntityAvatar, {
                                                                                    border: true,
                                                                                    symbol: $A.icons.ui.brain,
                                                                                    opacity: "0%",
                                                                                    className: "vp:opacity-50",
                                                                                })}
                                                                                <div>
                                                                                    <p class="vp:opacity-50">
                                                                                        <span>{$L.l703}</span>
                                                                                    </p>
                                                                                    <small>{$L.l704}</small>
                                                                                </div>
                                                                            </>
                                                                        )}
                                                                    </div>
                                                                </td>
                                                                <td>
                                                                    {model && (
                                                                        <>
                                                                            <p class="vp:text-tertiary">
                                                                                {$U.number.humanized(
                                                                                    model?.limits.context,
                                                                                )}
                                                                            </p>
                                                                            <small>${model?.costs.input}/m</small>
                                                                        </>
                                                                    )}
                                                                </td>
                                                                {canEdit && (
                                                                    <td>
                                                                        {m(FloatingPopper, {
                                                                            options: {
                                                                                trigger: "hover",
                                                                                placement: "bottom-end",
                                                                            },
                                                                            anchor: (
                                                                                <button class="vp:btn vp:btn-square vp:btn-sm">
                                                                                    <i class={$A.icons.ui.dotsThree} />
                                                                                </button>
                                                                            ),
                                                                            content: (close) => (
                                                                                <ul class="vp:sh-menu vp:text-smx">
                                                                                    {/** Update model */}
                                                                                    <li>
                                                                                        <button
                                                                                            class="vp:text-primary"
                                                                                            onclick={() =>
                                                                                                $U.dialog.open(
                                                                                                    AIModelUpdate,
                                                                                                    {
                                                                                                        entity: component,
                                                                                                        callback:
                                                                                                            getFreshList,
                                                                                                    },
                                                                                                )
                                                                                            }
                                                                                        >
                                                                                            <i
                                                                                                class={$A.icons.ui.edit}
                                                                                            ></i>
                                                                                            {$L.l710}
                                                                                        </button>
                                                                                    </li>
                                                                                    {/** Use Fallback */}
                                                                                    {model && (
                                                                                        <li>
                                                                                            <button
                                                                                                onclick={() => {
                                                                                                    setFallback(
                                                                                                        component,
                                                                                                    );
                                                                                                    close();
                                                                                                }}
                                                                                            >
                                                                                                <i
                                                                                                    class={
                                                                                                        $A.icons.ui
                                                                                                            .brain
                                                                                                    }
                                                                                                ></i>
                                                                                                {$L.l709}
                                                                                            </button>
                                                                                        </li>
                                                                                    )}
                                                                                </ul>
                                                                            ),
                                                                        })}
                                                                    </td>
                                                                )}
                                                            </tr>
                                                        );
                                                    })}
                                                </tbody>
                                            )}
                                        </>
                                    );
                                })}
                            </table>
                        </div>
                    )}
                </section>,
            );
        },
    };
};
