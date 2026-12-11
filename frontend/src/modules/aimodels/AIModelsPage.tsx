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
import { AIProvidersDialog } from "./AIProvidersDialog";

type Component = VPTypeAIModels.Component;

/** Short model name: drop the "Provider: " prefix the catalog puts on every name */
export const modelName = (model?: VPTypeAIModels.Model) => (model?.name || "").replace(/^[^:]+:\s*/, "");

/** Whether this component has anything set on it here (model or max tokens) that Reset would remove */
export const isOverridden = (component: Component) =>
    component.isFallback
        ? component.source == "company" || component.maxTokensSource == "company"
        : component.source == "override" || component.maxTokensSource == "override";

const tokens = (usage?: Component["usage"]) => (usage ? usage.inputTokens + usage.outputTokens : 0);

const money = (value = 0) => (value >= 100 ? `$${Math.round(value)}` : value >= 1 ? `$${value.toFixed(2)}` : value > 0 ? `$${value.toFixed(3)}` : "$0");

/** The model a component runs on, with where that choice comes from */
const ModelCell: m.Component<{ component: Component }> = {
    view: ({ attrs: { component } }) => {
        const { model, provider, source = "default", sourceLabel, usage } = component;
        return (
            <div class="vp:sh-row-profile" data-ai-model>
                {m(EntityAvatar, {
                    src: model?.image || provider?.image,
                    border: true,
                    symbol: $A.icons.ui.brain,
                    opacity: "0%",
                })}
                <div>
                    <p>
                        <span>{modelName(model) || "-"}</span>
                    </p>
                    <small data-ai-source={source} title={usage?.lastModel ? `${$L.l1864} ${usage.lastModel}` : undefined}>
                        {sourceLabel}
                    </small>
                </div>
            </div>
        );
    },
};

export const AIModelsPage: m.ClosureComponent = () => {
    let companyDefault = undefined as undefined | Component;
    const typesList: Array<{ id: string; name: string }> = [],
        tiersList: Array<{ id: string; name: string }> = [],
        sectionsList: Array<{ id: string; name: string; _expanded: boolean }> = [],
        providersList: Array<{ id: string; name: string; image?: string | null }> = [],
        componentsState = $U.http.collection<Component>({
            path: $V.api.endpoints.aimodels.components,
            route: $V.routes.list.aimodels,
            params: $V.routes.resolved.args,
        }),
        providersState = $U.http.collection<VPTypeAIModels.Provider>({
            path: $V.api.endpoints.aimodels.providers,
        }),
        getFreshList = () =>
            componentsState.get({ drop: true }).then((components) => {
                const index = components.findIndex(({ isFallback }) => isFallback);
                index >= 0 && (companyDefault = components.splice(index, 1)[0]);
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
        edit = (entity: Component) => $U.dialog.open(AIModelUpdate, { entity, fallback: entity.isFallback, callback: getFreshList }),
        reset = (entity: Component) =>
            $U.http
                .query({ method: "DELETE", url: $V.api.endpoints.aimodels.components, params: { id: entity.id } })
                .then(() => {
                    $U.toast.open({ type: "success", message: entity.name + " : " + $L.l106 });
                    getFreshList();
                }),
        filterOptions = [
            { field: "type", title: $L.l708, options: typesList, allowed: () => true },
            { field: "section", title: $L.l701, options: sectionsList, allowed: () => true },
            { field: "tier", title: $L.l702, options: tiersList, allowed: () => true },
            { field: "provider", title: $L.l700, options: providersList, allowed: () => true },
        ];
    getFreshList();
    providersState.get().then((platforms) => platforms.map(({ id, name, image }) => providersList.push({ id, name, image })));
    return {
        view: () => {
            const canEdit = $U.auth.can($A.permissions.aimodelUpdate, $A.scopes.aimodels),
                all = componentsState.data || [],
                overrides = all.filter(isOverridden).length,
                isActive = (c: Component) => !!c.usage?.requests || isOverridden(c),
                totals = all.reduce(
                    (sum, { usage }) => ({
                        calls: sum.calls + (usage?.requests || 0),
                        tokens: sum.tokens + tokens(usage),
                        cost: sum.cost + (usage?.cost || 0),
                    }),
                    { calls: 0, tokens: 0, cost: 0 },
                );
            return m(
                PageWrapper,
                { className: "AIModelsPage" },
                <section class="vp:sh-container-md" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header">
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.brain} />
                            {$L.l034}
                        </b>
                        {m(ListSearch, { state: componentsState })}
                        <div data-pageheader-tools>
                            <div class="vp:join vp:opacity-80">
                                {m(ListFilter, { state: componentsState, options: filterOptions })}
                                {m(ListSort, {
                                    state: componentsState,
                                    options: [
                                        { value: "name", title: $L.l064 },
                                        { value: "tier", title: $L.l705 },
                                        { value: "type", title: $L.l085 },
                                    ],
                                })}
                            </div>
                            {canEdit && (
                                <button
                                    class="vp:btn vp:btn-sm"
                                    onclick={() => $U.dialog.open(AIProvidersDialog, { callback: () => providersState.get({ drop: true }) })}
                                >
                                    <i class={$A.icons.ui.cloudServer} />
                                    {$L.l1885}
                                </button>
                            )}
                        </div>
                    </div>
                    <p data-ai-intro>{$L.l1845}</p>
                    {/** Summary: company default, usage, overrides */}
                    {componentsState.touched && (
                        <div data-ai-summary>
                            <article data-ai-default>
                                <small>{$L.l1846}</small>
                                {companyDefault ? m(ModelCell, { component: companyDefault }) : <span>-</span>}
                                {companyDefault?.maxTokens && (
                                    <small>
                                        {$L.l1851}: {$U.number.humanized(companyDefault.maxTokens)}
                                    </small>
                                )}
                                {canEdit && companyDefault && (
                                    <div>
                                        <button class="vp:btn vp:btn-sm vp:btn-primary" onclick={() => edit(companyDefault!)}>
                                            <i class={$A.icons.ui.edit} />
                                            {$L.l1862}
                                        </button>
                                        {isOverridden(companyDefault) && (
                                            <button class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => reset(companyDefault!)}>
                                                {$L.l1850}
                                            </button>
                                        )}
                                    </div>
                                )}
                            </article>
                            <article>
                                <small>{$L.l1847}</small>
                                <b>{money(totals.cost)}</b>
                                <span>
                                    {$U.number.humanized(totals.tokens)} {$L.l1854} · {$U.number.humanized(totals.calls)} {$L.l1853}
                                </span>
                                <small class="vp:opacity-60">{$L.l1855}</small>
                            </article>
                            <article>
                                <small>{$L.l1848}</small>
                                <b>{overrides}</b>
                                <span>{$L.l1863}</span>
                            </article>
                        </div>
                    )}
                    {!componentsState.touched ? (
                        m(SkeletonTable)
                    ) : !componentsState.data?.length ? (
                        m(NoData, { state: componentsState })
                    ) : (
                        <div class="vp:sh-list-table">
                            <table class="vp:table" data-components-list>
                                {sectionsList.map((section) => {
                                    // every component is listed (each can be overridden); the ones in use come first
                                    const inSection = componentsState.data?.filter((c) => c.section.key == section.id) || [],
                                        idleCount = inSection.filter((c) => !isActive(c)).length,
                                        components = [...inSection.filter(isActive), ...inSection.filter((c) => !isActive(c))];
                                    if (!inSection.length) return null;
                                    return (
                                        <>
                                            <thead>
                                                <tr>
                                                    <th colspan={canEdit ? 4 : 3}>
                                                        {section.name}
                                                        <small data-ai-section-count>
                                                            {inSection.length - idleCount} / {inSection.length} {$L.l1870}
                                                        </small>
                                                    </th>
                                                    <td>
                                                        <button
                                                            class="vp:btn vp:btn-square vp:btn-sm vp:btn-ghost"
                                                            onclick={() => (section._expanded = !section._expanded)}
                                                        >
                                                            <i class={section._expanded ? $A.icons.ui.chevronUp : $A.icons.ui.chevronDown} />
                                                        </button>
                                                    </td>
                                                </tr>
                                            </thead>
                                            {section._expanded && (
                                                <tbody>
                                                    {components.length > 0 && (
                                                    <tr data-component-header data-no-details>
                                                        <td>{$L.l706}</td>
                                                        <td>{$L.l1857}</td>
                                                        <td>{$L.l1851}</td>
                                                        <td>{$L.l1847}</td>
                                                        {canEdit && <td />}
                                                    </tr>
                                                    )}
                                                    {components.map((component) => {
                                                        const { usage, maxTokens, maxTokensSource } = component,
                                                            overridden = isOverridden(component);
                                                        return (
                                                            <tr
                                                                data-no-details
                                                                data-ai-overridden={overridden ? "on" : undefined}
                                                                data-ai-unused={isActive(component) ? undefined : "on"}
                                                            >
                                                                <td>{m(AIComponentProfile, { entity: component, profile: { bold: true } })}</td>
                                                                <td>{m(ModelCell, { component })}</td>
                                                                <td>
                                                                    {maxTokens ? (
                                                                        <span data-ai-source={maxTokensSource}>{$U.number.humanized(maxTokens)}</span>
                                                                    ) : (
                                                                        <span class="vp:opacity-50">{$L.l1852}</span>
                                                                    )}
                                                                </td>
                                                                <td data-ai-usage>
                                                                    {usage?.requests ? (
                                                                        <>
                                                                            <b>{$U.number.humanized(tokens(usage))}</b>
                                                                            <small>
                                                                                {money(usage.cost)} · {usage.requests} {$L.l1853}
                                                                            </small>
                                                                        </>
                                                                    ) : (
                                                                        <small class="vp:opacity-50">{$L.l1861}</small>
                                                                    )}
                                                                </td>
                                                                {canEdit && (
                                                                    <td data-ai-actions>
                                                                        {overridden &&
                                                                            m(FloatingPopper, {
                                                                                options: { mode: "tooltip" },
                                                                                anchor: (
                                                                                    <button class="vp:btn vp:btn-xs vp:btn-ghost" onclick={() => reset(component)}>
                                                                                        {$L.l1850}
                                                                                    </button>
                                                                                ),
                                                                                content: `${$L.l1856}: ${modelName(component.inherited?.model)} · ${component.inherited?.sourceLabel || ""}`,
                                                                            })}
                                                                        <button class="vp:btn vp:btn-xs vp:btn-soft vp:btn-primary" onclick={() => edit(component)}>
                                                                            {$L.l1849}
                                                                        </button>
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
