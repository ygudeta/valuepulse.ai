import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSort } from "@elements/ListSort";
import { ListSearch } from "@elements/ListSearch";
import { ListDelete } from "@elements/ListDelete";
import { ListSelect } from "@elements/ListSelect";
import { ListFilter } from "@elements/ListFilter";
import { PageWrapper } from "@elements/PageWrapper";
import { ListPaginate } from "@elements/ListPaginate";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ProductUpsert } from "@modules/products/ProductUpsert";
import { ProductCounts } from "@modules/products/ProductCounts";
import { ProductProfile } from "@modules/products/ProductProfile";
import { ProductOptions } from "@modules/products/ProductOptions";
import { ProductRecords } from "@modules/products/ProductRecords";
import { ProductOntology } from "@modules/products/lazyProductOntology";
import { ProductCondition } from "@modules/products/ProductCondition";

const SkeletonProducts: m.Component<{ repeat?: number }> = {
    onbeforeupdate: () => false,
    view: ({ attrs: { repeat = 6 } }) => (
        <ul data-products-cards>
            {Array(repeat)
                .fill(0)
                .map(() => (
                    <li>
                        <div class="vp:flex vp:justify-between vp:gap-2 vp:p-4 vp:pb-0">
                            <span class="vp:mask vp:size-9 vp:skeleton vp:mask-squircle"></span>
                            <button class="vp:ml-auto vp:h-6 vp:w-16 vp:skeleton"></button>
                            <button class="vp:size-6 vp:skeleton"></button>
                        </div>
                        <div class="vp:grid vp:gap-4 vp:px-4 vp:py-2">
                            <p class="vp:h-6 vp:skeleton" style={`width:${$U.random.between(30, 70)}%`}></p>
                            <p class="vp:h-4 vp:skeleton" style={`width:${$U.random.between(70, 100)}%`}></p>
                        </div>
                        <div class="vp:h-12 vp:bg-base-200"></div>
                    </li>
                ))}
        </ul>
    ),
};

export const ProductsList: m.ClosureComponent = () => {
    // links in action / automation emails: /products?actions=295, /products?automations=295
    {
        // /products?ontology=295 opens the product's ontology (its header has Actions, Automations and Apps)
        const panel = m.route.param("automations") ? "automations" : m.route.param("actions") ? "actions" : m.route.param("ontology") ? "ontology" : null;
        const id = panel && m.route.param(panel);
        if (panel && id && /^\d+$/.test(String(id)))
            $U.http
                .query<any>({ url: `/products/${id}`, background: true } as any)
                .then((r: any) => {
                    const product = r?.data ?? r;
                    if (product?.id) $U.dialog.open(ProductOntology, { product, openPanel: panel == "ontology" ? undefined : panel });
                })
                .catch(() => undefined);
    }
    // a direct link, /products/304: the list with that product's panel open. Someone who can't see the product gets the
    // panel's no-access view (named from the 403 when the server allows it), not a silent trip home.
    const linked = m.route.param("id");
    if (linked && /^\d+$/.test(String(linked)) && !$V.api.isProto)
        $U.http
            .query<any>({ url: `/products/${linked}`, background: true } as any)
            .then((r: any) => r?.data ?? r)
            .catch(async (e: any) => {
                // no access: the list's own card (when listed) gives the panel its icon and domain
                await Promise.resolve((productsState as any).response).catch(() => undefined);
                const listed = productsState.data?.find((p) => String(p.id) == String(linked));
                return listed ?? { id: String(linked), name: typeof e?.response?.name == "string" ? e.response.name : "" };
            })
            .then((product: any) => void (product?.id != null && $U.dialog.open(ProductRecords, { entity: { ...product, id: String(product.id) }, tab: "details", callbacks: { update: () => productsState.get({ drop: true }), delete: () => productsState.get({ drop: true }) } })));
    const { id: _linkedId, ...listArgs } = ($V.routes.resolved.args ?? {}) as Record<string, any>;
    const productsState = $U.http.collection<VPTypeProducts.CompoundLight>({
            path: $V.api.endpoints.products.collection,
            route: $V.routes.list.products,
            // the link's :id is not a list filter
            params: linked ? listArgs : $V.routes.resolved.args,
        }),
        getFreshList = () => productsState.get({ drop: true }),
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "kit",
                title: $L.l085,
                options: [
                    { id: "asset", name: $L.l159 },
                    { id: "360", name: $L.l160 },
                ],
                allowed: () => true,
            },
            {
                field: "lifecycle",
                title: $L.l040,
                options: [
                    { id: "certified", name: $L.l141, color: "success" },
                    { id: "archived", name: $L.l143, color: "secondary" },
                    { id: "draft", name: $L.l403 },
                ],
                allowed: () => true,
            },
            {
                field: "sensitivity",
                title: $L.l1475,
                options: [
                    { id: "internal", name: $L.l1468, color: "success" },
                    { id: "confidential", name: $L.l1469, color: "warning" },
                    { id: "restricted", name: $L.l960, color: "error" },
                ],
                allowed: () => true,
            },
            {
                field: "department",
                title: $L.l073,
                pick: {
                    store: {},
                    from: "department",
                    attached: "departments",
                    path: $V.api.endpoints.companies.document,
                    params: { id: $V.user.me.company?.id },
                },
                allowed: () => true,
            },
            {
                field: "repository",
                title: $L.l042,
                from: "repository",
                pick: { store: {} },
                allowed: () => $U.auth.can($A.permissions.connectionsList, $A.scopes.connections),
            },
            {
                field: "owner",
                title: $L.l501,
                pick: {
                    store: {},
                    from: "user",
                    path: $V.api.endpoints.users.collection,
                },
                allowed: () => $U.auth.can($A.permissions.usersList, $A.scopes.users),
            },
        ];
    getFreshList();
    return {
        view: () => {
            const selections = productsState.selection?.get(),
                canBulkDelete = $U.auth.can($A.permissions.productsBulkDelete, $A.scopes.products);
            return m(
                PageWrapper,
                { className: "ProductsList" },
                <section class="vp:sh-container-lg" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header" oncreate={$U.dom.centerPageHeader}>
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.widgetDT} />
                            {$L.l006}
                        </b>
                        {/** Search */}
                        {m(ListSearch, { state: productsState })}
                        {/** Tools */}
                        <div data-pageheader-tools>
                            {/** Select All */}
                            {canBulkDelete && m(ListSelect, { state: productsState })}
                            {/** Delete, Filter & Sort */}
                            <div class="vp:join vp:opacity-80">
                                {/** Delete */}
                                {canBulkDelete &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: (
                                            <button
                                                class="vp:join-item vp:btn vp:btn-square vp:btn-error"
                                                disabled={!selections?.any}
                                                onclick={() =>
                                                    $U.dialog.open(ListDelete, {
                                                        title: $L.l006,
                                                        field: "products",
                                                        from: "product",
                                                        callback: callbacks.delete,
                                                        path: $V.api.endpoints.products.collection,
                                                        entities: selections?.list,
                                                    })
                                                }
                                            >
                                                <i class={$A.icons.ui.delete} />
                                            </button>
                                        ),
                                        content: $L.l117,
                                    })}
                                {/** Filter */}
                                {m(ListFilter, { state: productsState, options: filterOptions })}
                                {/** Sort */}
                                {m(ListSort, {
                                    state: productsState,
                                    options: [
                                        { value: "kit", title: $L.l085 }, //Type
                                        { value: "name", title: $L.l064 }, //Name
                                        { value: "department", title: $L.l094 }, //Department
                                        { value: "created", title: $L.l089 }, //Created
                                        { value: "certification", title: $L.l040 }, //Status
                                    ],
                                })}
                            </div>
                            {/** Add */}
                            {$U.auth.can($A.permissions.productCreate, $A.scopes.products) && (
                                <button
                                    class="vp:btn vp:btn-primary"
                                    onclick={() => $U.dialog.open(ProductUpsert, { callback: callbacks.update })}
                                >
                                    <i class={$A.icons.ui.plus} />
                                    {$L.l046}
                                </button>
                            )}
                        </div>
                    </div>
                    {!productsState.touched ? (
                        /** Skeleton List */
                        m(SkeletonProducts)
                    ) : !productsState.data?.length ? (
                        /** No Data */
                        m(NoData, { state: productsState })
                    ) : (
                        /** Page Items */
                        <ul data-products-cards>
                            {productsState.data.map((product, index) => {
                                const canDetailsRead = $U.auth.can(
                                        $A.permissions.productDetailsRead,
                                        $A.scopes.products,
                                        product,
                                    ),
                                    isKit360 = product.kit == "360",
                                    Avatar = m(EntityAvatar, {
                                        border: true,
                                        color: product?.color || product.department?.color,
                                        symbol: product?.symbol || product.department?.symbol,
                                    });
                                return (
                                    <li
                                        aria-setsize={Number(productsState.meta?.total) || productsState.data?.length}
                                        aria-posinset={(Number(productsState.params?.skip) || 0) + index + 1}
                                        data-no-details={!canDetailsRead}
                                        class={
                                            productsState.selection?.set.has(product.id)
                                                ? "vp:sh-selected-item"
                                                : undefined
                                        }
                                        onclick={() =>
                                            canDetailsRead &&
                                            $U.dialog.open(ProductRecords, {
                                                entity: product,
                                                tab: "details",
                                                callbacks,
                                            })
                                        }
                                    >
                                        <div class="vp:grid vp:gap-4 vp:px-4">
                                            {/** 360 */}
                                            {isKit360 && (
                                                <div data-kit-360>
                                                    {Avatar}
                                                    {Avatar}
                                                </div>
                                            )}
                                            {/** Top */}
                                            <div class="vp:flex vp:flex-wrap vp:gap-4 vp:overflow-hidden">
                                                <div class="vp:flex vp:flex-1 vp:items-center vp:gap-3 vp:overflow-hidden">
                                                    {Avatar}
                                                    <small class="vp:truncate vp:font-stretch-ultra-condensed vp:opacity-50">
                                                        {product.department?.name}
                                                    </small>
                                                </div>
                                                <div data-card-actions>
                                                    <div class="vp:join">
                                                        {/** Details */}
                                                        {canDetailsRead && (
                                                            <button class="vp:join-item vp:btn vp:pl-2 vp:btn-sm">
                                                                <i class={$A.icons.ui.note} />
                                                                {$L.l041}
                                                            </button>
                                                        )}
                                                        {/** Options Menu */}
                                                        {m(ProductOptions, {
                                                            entity: product,
                                                            omit: ["details"],
                                                            compact: true,
                                                            propagate: false,
                                                            callbacks,
                                                        })}
                                                    </div>
                                                    {/** Sensitivity */}
                                                    {(() => {
                                                        const v = product.sensitivity ?? "internal",
                                                            [label, hint, icon] =
                                                                v == "restricted"
                                                                    ? [
                                                                          $L.l960,
                                                                          $L.l5129,
                                                                          "vp:i-[hugeicons--square-lock-02]",
                                                                      ]
                                                                    : v == "confidential"
                                                                      ? [
                                                                            $L.l1469,
                                                                            $L.l5128,
                                                                            "vp:i-[hugeicons--view-off-slash]",
                                                                        ]
                                                                      : [
                                                                            $L.l1468,
                                                                            $L.l5127,
                                                                            "vp:i-[hugeicons--building-03]",
                                                                        ];
                                                        return (
                                                            <span
                                                                data-card-sens={v}
                                                                title={$L.l5159
                                                                    .replace("%level%", label)
                                                                    .replace("%hint%", hint)}
                                                            >
                                                                <i class={icon} />
                                                                {label}
                                                            </span>
                                                        );
                                                    })()}
                                                </div>
                                            </div>
                                            {/** Middle */}
                                            {m(ProductProfile, {
                                                entity: product,
                                                profile: {
                                                    avatar: false,
                                                    bold: true,
                                                    className: "vp:text-sm",
                                                    tooltip: false,
                                                    host: true,
                                                    alternate: true,
                                                    link: false,
                                                },
                                            })}
                                            <small class="vp:text-xs vp:text-ash">
                                                {$U.text.ellipsis(product.note, 150)}
                                            </small>
                                        </div>
                                        <div data-product-footer>
                                            {/* Product Condition */}
                                            {m(ProductCondition, { entity: product })}
                                            {/** Product Counts */}
                                            {m(ProductCounts, { entity: product })}
                                            {/** Select Deselect */}
                                            {canBulkDelete &&
                                                m(ListSelect, {
                                                    state: productsState,
                                                    item: product,
                                                    className: "vp:ml-auto",
                                                })}
                                        </div>
                                    </li>
                                );
                            })}
                        </ul>
                    )}
                    {/** Page Footer */}
                    {m(ListPaginate, { state: productsState })}
                </section>,
            );
        },
    };
};
