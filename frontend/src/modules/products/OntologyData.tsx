import m from "mithril";
import { ontologyEngine } from "@modules/products/OntologyEngine";
import { RowActions } from "@modules/products/OntologyActions";
import { ObjectExplorer } from "@modules/products/ObjectExplorer";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import type { Placement } from "@floating-ui/dom";
import { ListSearch } from "@elements/ListSearch";
import { ScrollThumb } from "@elements/ScrollThumb";
import { EntityExport } from "@elements/EntityExport";
import { ListPaginate } from "@elements/ListPaginate";
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";

interface OntologyData {
    product: VPTypeProducts.CompoundLight;
    data: TypeOntologyDataView;
}

type TypeItem = VPTypeProducts.OntologyItemsData[number];
type TypeItemsState = VPTypeApp.ArchetypeState<TypeItem, true>;
type TypeEntity = VPTypeProducts.OntologyEntityNode;
type TypeTrail = Array<TypeOntologyTrailStep>;

export type TypeOntologyTrailStep = {
    entity: TypeEntity;
    item?: { key: string; label: string; values?: VPTypeProducts.OntologyItemValues };
};

export type TypeOntologyDataView = {
    trail: TypeTrail;
    states: Map<string, TypeItemsState>;
    items?: Map<string, VPTypeProducts.OntologyItemValues>;
    state?: TypeItemsState;
};

const trailKey = (trail: TypeTrail) => {
        let key = trail[0].entity.key;
        for (let i = 1; i < trail.length; i++) {
            const step = trail[i];
            if (step.item) key += `${$V.separator}${step.item.key}`;
            else if (trail[i - 1]?.item) key += `${$V.separator}${step.entity.key}`;
        }
        return key;
    },
    entityLinks = (entity: TypeEntity) => (entity._links || []).map(({ entity }: { entity: TypeEntity }) => entity),
    stepLabels = (step: TypeOntologyTrailStep) => ({
        title: step.item?.label ?? step.entity.name,
        subtitle: step.item ? step.entity.name : $L.l730,
    }),
    nextListIndex = (trail: TypeTrail, from: number) => {
        for (let i = from + 1; i < trail.length; i++) if (!trail[i].item) return i;
        return -1;
    },
    displayIndices = (trail: TypeTrail) => {
        if (trail.length <= 1) return [0];
        const indices = [] as Array<number>;
        for (let i = 1; i < trail.length; i++) trail[i].item && indices.push(i);
        return (indices.push(trail.length - 1), indices);
    },
    cachedItemKey = (step: TypeOntologyTrailStep) =>
        step.item ? `${step.entity.key}${$V.separator}${step.item.key}` : "",
    hydrateTrail = (view: TypeOntologyDataView, trail: TypeTrail) =>
        trail.map((step) => {
            if (step.item?.values?.length) (view.items ??= new Map()).set(cachedItemKey(step), step.item.values);
            if (!step.item || step.item.values?.length) return step;
            const values = view.items?.get(cachedItemKey(step));
            return values ? { ...step, item: { ...step.item, values } } : step;
        }),
    itemValues = (view: TypeOntologyDataView, trail: TypeTrail, index: number) => {
        const step = trail[index];
        if (!step?.item) return;
        if (step.item.values?.length) return step.item.values;
        const cachedValues = view.items?.get(cachedItemKey(step));
        if (cachedValues) return cachedValues;
        return view.states.get(trailKey(trail.slice(0, index)))?.data?.find(({ key }) => key == step.item!.key)?.values;
    },
    crumbActive = (displayIndex: number, total: number) =>
        displayIndex == total - 1 || total == 2 || (total > 2 && displayIndex == total - 2),
    resolveState = (view: TypeOntologyDataView, productId: string) => {
        const key = trailKey(view.trail);
        let state = view.states.get(key);
        if (!state) {
            const list = view.trail.at(-1)!,
                parent = view.trail.at(-2),
                context = parent?.item ? { concept: parent.entity.key, item: parent.item.key } : {};
            view.states.set(
                key,
                (state = $U.http.collection<TypeItem>({
                    path: $V.api.endpoints.products.ontologyData,
                    params: {
                        id: productId,
                        key: list.entity.key,
                        limit: $V.sizes.graph.limits.instances,
                        ...context,
                        ...ontologyEngine.params(productId),
                    },
                })),
            );
        }
        return state;
    },
    exploreChevron = (disabled?: boolean) => (
        <button disabled={disabled} class="vp:btn vp:btn-square vp:btn-xs vp:print:hidden">
            <i class={$A.icons.ui.chevronRight} />
        </button>
    );

interface OntologyExplorePopper {
    placement: Placement;
    anchor: m.Children;
    title: string;
    subtitle: string;
    links: TypeEntity[];
    activeKey?: string;
    scrollCrumbsToEnd?: boolean;
    scrollTrailToEnd?: () => void | Promise<void>;
    onPick: (entity: TypeEntity, close: () => void) => void;
}

const OntologyExplorePopper: m.Component<OntologyExplorePopper> = {
    view: ({
        attrs: { anchor, links, title, subtitle, placement, activeKey, scrollCrumbsToEnd, scrollTrailToEnd, onPick },
    }) =>
        m(FloatingPopper, {
            options: { trigger: "hover", placement, arrow: true, frame: 0.75 },
            anchor,
            content: (close) => (
                <ul class="vp:sh-menu vp:text-smx">
                    <li data-menu-title class="vp:pb-0 vp:text-base-content">
                        {title}
                    </li>
                    <li data-menu-title class="vp:py-0 vp:text-ash/80">
                        {subtitle}
                    </li>
                    <li class="vp:mx-1.5!"></li>
                    <li data-menu-title class="vp:pt-0" style="font-size: 0.625rem;">
                        {$L.l729}
                    </li>
                    {links.map((entity) => (
                        <li class={activeKey == entity.key ? "vp:menu-disabled" : undefined}>
                            <button
                                onclick={() => {
                                    onPick(entity, close);
                                    scrollCrumbsToEnd && scrollTrailToEnd?.();
                                }}
                            >
                                <i class={`${$A.icons.ui.relationship} vp:text-xs!`} />
                                {entity.name}
                            </button>
                        </li>
                    ))}
                </ul>
            ),
        }),
};

interface OntologyTrailCrumb {
    data: TypeOntologyDataView;
    index: number;
    displayIndex: number;
    total: number;
    onGoto: (index: number) => void;
}

const OntologyTrailCrumb: m.Component<OntologyTrailCrumb> = {
    view: ({ attrs: { data, index, displayIndex, total, onGoto } }) => {
        const step = data.trail[index],
            { title, subtitle } = stepLabels(step),
            values = itemValues(data, data.trail, index),
            hasTooltip = step.item && values?.length,
            labels = (
                <>
                    <b>
                        <span>{title}</span>
                        {hasTooltip && <i class={$A.icons.ui.info} />}
                    </b>
                    <em>{subtitle}</em>
                </>
            ),
            anchor = (
                <div
                    data-trail-crumb
                    {...(!crumbActive(displayIndex, total)
                        ? { "data-trail-link": true, onclick: () => onGoto(index) }
                        : {})}
                >
                    {labels}
                </div>
            );
        return hasTooltip
            ? m(FloatingPopper, {
                  options: { mode: "tooltip" },
                  anchor,
                  content: (
                      <div class="vp:max-w-96">
                          <b class="vp:border-b vp:border-base-content/7 vp:p-2">
                              {title}
                              <small>{subtitle}</small>
                          </b>
                          <table class="vp:table vp:-mt-2 vp:mb-1 vp:table-xs vp:[&_td]:opacity-70">
                              <tbody>
                                  {step.entity.attributes?.map(({ name }, column) => (
                                      <tr>
                                          <td>{name}</td>
                                          <th>{values[column]}</th>
                                      </tr>
                                  ))}
                              </tbody>
                          </table>
                      </div>
                  ),
              })
            : anchor;
    },
};

interface OntologyTrail {
    data: TypeOntologyDataView;
    indices: Array<number>;
    scrollTrailToEnd: () => void | Promise<void>;
    onTrailElement: (trailElement: HTMLElement | undefined) => void;
    onGoto: (index: number) => void;
    onRelate: (index: number, entity: TypeEntity, close: () => void) => void;
    disabled?: boolean;
}

const OntologyTrail: m.ClosureComponent<OntologyTrail> = () => {
    let previousIndicesLength = 0;
    return {
        oncreate: ({ attrs, dom }) => {
            attrs.onTrailElement(dom as HTMLElement);
            previousIndicesLength = attrs.indices.length;
            attrs.scrollTrailToEnd();
        },
        onupdate: ({ attrs }) => {
            const indicesLength = attrs.indices.length;
            indicesLength > previousIndicesLength && attrs.scrollTrailToEnd();
            previousIndicesLength = indicesLength;
        },
        onremove: ({ attrs }) => attrs.onTrailElement(undefined),
        view: ({ attrs: { data, indices, onGoto, onRelate, disabled } }) => {
            const { trail } = data;
            return (
                <fieldset disabled={disabled} data-ontology-trail>
                    <ul data-scroll-content>
                        {indices.map((trailIndex, displayIndex) => {
                            const step = trail[trailIndex],
                                current = displayIndex == indices.length - 1,
                                nextList = nextListIndex(trail, trailIndex),
                                canExplore = step.item && nextList > 0;
                            return (
                                <li>
                                    {m(OntologyTrailCrumb, {
                                        data,
                                        index: trailIndex,
                                        displayIndex,
                                        total: indices.length,
                                        onGoto,
                                    })}
                                    {!current &&
                                        canExplore &&
                                        m(OntologyExplorePopper, {
                                            ...stepLabels(step),
                                            placement: "bottom",
                                            links: entityLinks(step.entity),
                                            activeKey: trail[nextList].entity.key,
                                            onPick: (entity, close) => onRelate(trailIndex, entity, close),
                                            anchor: exploreChevron(),
                                        })}
                                </li>
                            );
                        })}
                    </ul>
                    {m(ScrollThumb, { orientation: "horizontal", invisible: true })}
                </fieldset>
            );
        },
    };
};

export const OntologyData: m.ClosureComponent<OntologyData> = ({ attrs: { data, product } }) => {
    let state = (data.state ??= resolveState(data, product.id)),
        exploring = false,
        trailElement: HTMLElement | undefined,
        previewTableElement: HTMLElement | undefined;
    state.touched || state.get({ drop: true, reset: false });
    const scrollTrailToEnd = async () => {
            await $U.dom.nextFrame();
            trailElement?.scrollTo({ left: trailElement.scrollWidth, behavior: "smooth" });
        },
        applyTrail = (trail: TypeTrail, close?: () => void) => {
            data.trail = hydrateTrail(data, trail);
            state = data.state = resolveState(data, product.id);
            state.touched || state.get({ drop: true, reset: false });
            close?.();
        },
        nav = {
            home: () => applyTrail([data.trail[0]]),
            goto: (index: number) => {
                const { trail } = data,
                    step = trail[index];
                applyTrail(trail.slice(0, step.item && trail[index + 1] ? index + 2 : index + 1));
            },
            drill: (
                itemKey: string,
                label: string,
                values: VPTypeProducts.OntologyItemValues,
                link: TypeEntity,
                close?: () => void,
            ) => {
                const list = data.trail.at(-1)!;
                applyTrail(
                    [...data.trail, { entity: list.entity, item: { key: itemKey, label, values } }, { entity: link }],
                    close,
                );
            },
            relate: (index: number, link: TypeEntity, close: () => void) => {
                const { trail } = data,
                    step = trail[index],
                    next = nextListIndex(trail, index);
                if (trail[next]?.entity.key == link.key) return close();
                applyTrail([...trail.slice(0, index + (step.item ? 1 : 2)), { entity: link }], close);
            },
        };
    return {
        view: () => {
            const { trail } = data,
                list = trail.at(-1)!,
                links = entityLinks(list.entity),
                skip = Number(state.params[$V.parameters.queries.skip] ?? $V.sizes.collection.skip),
                instances = state.data,
                /** Server explanation for an empty or ambiguous linked list (meta.notice). */
                notice = (state.meta as any)?.notice as
                    | { code: "no-link-value" | "no-match" | "shared-link-value" | "source-not-found"; message: string }
                    | null
                    | undefined,
                properties = list.entity.attributes,
                indices = displayIndices(trail),
                disabled = !state.touched || state.loading;
            if (exploring)
                return m(ObjectExplorer, {
                    productId: product.id,
                    entityKey: list.entity.key,
                    onClose: () => (exploring = false),
                });
            return (
                <div data-preview-body>
                    <div class="vp:flex vp:justify-end vp:px-2 vp:pt-1 vp:print:hidden">
                        <button type="button" class="vp:btn vp:btn-sm" data-explore-open onclick={() => (exploring = true)}>
                            <i class="vp:i-[hugeicons--search-list-01]" />
                            Explore objects
                        </button>
                    </div>
                    <div data-preview-nav>
                        <fieldset class="vp:join" disabled={disabled}>
                            {m(EntityExport, {
                                title: list.entity.name,
                                className: "vp:btn-sm vp:btn-square vp:join-item",
                                omit: ["sql", "copy"],
                                placement: "bottom-start",
                                output: {
                                    type: "table",
                                    columns:
                                        properties?.map(({ type, name }) => ({
                                            type: type as VPTypeData.ColumnType,
                                            name,
                                        })) || [],
                                    rows: instances?.map(({ values }) => values) || [],
                                },
                                print: () => previewTableElement ?? null,
                            })}
                            {trail.length > 1 &&
                                m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button class="vp:join-item vp:btn vp:btn-square vp:btn-sm" onclick={nav.home}>
                                            <i class={$A.icons.ui.home} />
                                        </button>
                                    ),
                                    content: trail[0].entity.name,
                                })}
                        </fieldset>
                        {m(OntologyTrail, {
                            data,
                            indices,
                            disabled,
                            scrollTrailToEnd,
                            onTrailElement: (trailElementNode) => (trailElement = trailElementNode),
                            onGoto: nav.goto,
                            onRelate: nav.relate,
                        })}
                        {m(ListSearch, {
                            state,
                            mode: "virtual",
                            className: "vp:input-sm! vp:max-w-48 vp:border-dashed vp:ml-auto",
                        })}
                    </div>
                    {state.touched && !state.loading && notice && !!instances?.length && (
                        <p role="note" data-ontology-notice={notice.code}>
                            <i class="vp:i-[hugeicons--alert-02]" />
                            {notice.message}
                        </p>
                    )}
                    <div class="vp:flex vp:grow vp:flex-col vp:overflow-auto">
                        {!state.touched ? (
                            m(SkeletonTable, { plain: true })
                        ) : !instances?.length ? (
                            notice ? (
                                m(NoData, {
                                    symbol: "vp:i-[hugeicons--link-broken-02]",
                                    title: $L.l836,
                                    description: notice.message,
                                })
                            ) : (
                                m(NoData, { state })
                            )
                        ) : (
                            <table
                                data-preview-table
                                class="vp:table-pin-cols vp:table-pin-rows vp:table vp:table-xs"
                                oncreate={({ dom }) => (previewTableElement = dom as HTMLElement)}
                                onremove={() => (previewTableElement = undefined)}
                            >
                                <thead class="vp:bg-primary vp:font-outfit vp:text-xs vp:text-base-content/66">
                                    <tr>
                                        <th class="vp:z-1">
                                            {!!links.length && (
                                                <i
                                                    class={`${$A.icons.ui.chevronRight} vp:mr-4 vp:ml-1 vp:text-xs vp:print:hidden`}
                                                />
                                            )}
                                            <i class={$A.icons.ui.number} />
                                        </th>
                                        {properties?.map(({ name, grounded }) => (
                                            <td data-ungrounded={grounded === false ? "" : undefined}>
                                                {grounded === false
                                                    ? m(FloatingPopper, {
                                                          options: { mode: "tooltip" },
                                                          anchor: (
                                                              <span class="vp:inline-flex vp:items-center vp:gap-1 vp:text-warning">
                                                                  <i
                                                                      class="vp:i-[hugeicons--alert-02]"
                                                                      aria-label={$L.l831}
                                                                  />
                                                                  {name}
                                                              </span>
                                                          ),
                                                          content: <div class="vp:max-w-64">{$L.l831}</div>,
                                                      })
                                                    : name}
                                            </td>
                                        ))}
                                    </tr>
                                </thead>
                                <tbody>
                                    {instances.map(({ key, values, fields }: any, index) => {
                                        const label = String(values?.[0] ?? key);
                                        return (
                                            <tr>
                                                <th>
                                                    <div>
                                                        {!!links.length &&
                                                            m(OntologyExplorePopper, {
                                                                placement: "right-start",
                                                                title: label,
                                                                subtitle: list.entity.name,
                                                                links,
                                                                scrollCrumbsToEnd: true,
                                                                scrollTrailToEnd,
                                                                onPick: (entity, close) =>
                                                                    nav.drill(key, label, values, entity, close),
                                                                anchor: exploreChevron(disabled),
                                                            })}
                                                        {index + 1 + skip}
                                                        {/** ⚡ actions on this row (ground an aircraft...) */}
                                                        {m(RowActions, {
                                                            productId: product.id,
                                                            entityKey: list.entity.key,
                                                            entityName: list.entity.name,
                                                            fields,
                                                        })}
                                                    </div>
                                                </th>
                                                {properties?.map((_, column) => (
                                                    <td>{values?.[column]}</td>
                                                ))}
                                            </tr>
                                        );
                                    })}
                                </tbody>
                            </table>
                        )}
                    </div>
                    {m(ListPaginate, { state, mode: "virtual", compact: true, className: "vp:!py-0" })}
                </div>
            );
        },
    };
};
