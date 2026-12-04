import m from "mithril";
import { isProductCertified } from "@modules/products/ProductCondition";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { ListDelete } from "@elements/ListDelete";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ThreadDrawer } from "@modules/aichats/ThreadDrawer";
import { ProductStage } from "@modules/products/ProductStage";
import { ProductUpsert } from "@modules/products/ProductUpsert";
import { ProductRecords } from "@modules/products/ProductRecords";
import { ProductOntology } from "@modules/products/ProductOntology";
import { WorkflowRequest } from "@modules/workflows/WorkflowRequest";
import { RepositoryLineage } from "@modules/repositories/RepositoryLineage";

export interface ProductOptions {
    entity: VPTypeProducts.CompoundLight;
    anchor?: m.Children;
    compact?: boolean;
    priority?: boolean;
    propagate?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    omit?: Array<
        | "details"
        | "glossary"
        | "insights"
        | "semantics"
        | "permissions"
        | "audit"
        | "explorer"
        | "workflows"
        | "request"
        | "certify"
        | "draft"
        | "archive"
    >;
}

export const ProductOptions: m.Component<ProductOptions> = {
    view: ({ attrs: { entity, anchor, omit, compact, callbacks, propagate } }) => {
        const isCertified = isProductCertified(entity.certification),
            isArchived = !!entity.archival,
            isDraft = !(isCertified || isArchived),
            isKit360 = entity.kit == "360",
            record = [
                /** Details */
                omit?.includes("details") ||
                !$U.auth.can($A.permissions.productDetailsRead, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(ProductRecords, {
                                    entity,
                                    callbacks,
                                    tab: "details",
                                })
                            }
                        >
                            <i class={$A.icons.ui.note} />
                            {$L.l041}
                        </button>
                    </li>
                ),
                /** Glossary */
                omit?.includes("glossary") ||
                !$U.auth.can($A.permissions.productGlossaryRead, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(ProductRecords, {
                                    entity,
                                    callbacks,
                                    tab: "glossary",
                                })
                            }
                        >
                            <i class={$A.icons.ui.bookOpen} />
                            {$L.l217}
                        </button>
                    </li>
                ),
                /** Insights */
                omit?.includes("insights") ||
                !$U.auth.can($A.permissions.productInsightsRead, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(ProductRecords, {
                                    entity,
                                    callbacks,
                                    tab: "insights",
                                })
                            }
                        >
                            <i class={$A.icons.ui.chartHistogram} />
                            {$L.l164}
                        </button>
                    </li>
                ),
                /** Semantics */
                omit?.includes("semantics") ||
                !$U.auth.can($A.permissions.productSemanticsRead, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(ProductRecords, {
                                    entity,
                                    callbacks,
                                    tab: "semantics",
                                })
                            }
                        >
                            <i class={$A.icons.ui.database} />
                            {$L.l441}
                        </button>
                    </li>
                ),
                /** Permissions */
                omit?.includes("permissions") ||
                !$U.auth.can($A.permissions.productPermissionsList, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(ProductRecords, {
                                    entity,
                                    callbacks,
                                    tab: "permissions",
                                })
                            }
                        >
                            <i class={$A.icons.ui.key} />
                            {$L.l092}
                        </button>
                    </li>
                ),
                /** Audit */
                omit?.includes("audit") ||
                !$U.auth.can($A.permissions.productAuditRead, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(ProductRecords, {
                                    entity,
                                    callbacks,
                                    tab: "audit",
                                })
                            }
                        >
                            <i class={$A.icons.ui.audit} />
                            {$L.l043}
                        </button>
                    </li>
                ),
            ],
            workflow = [
                /** DecisionIQ lives in its own module: open this product there */
                entity?.kit != "360" ||
                !$U.auth.can($A.permissions.productOntologyRead, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button onclick={() => m.route.set(`/decisioniq/${entity.id}`)}>
                            <i class="vp:i-[hugeicons--chart-relationship]" />
                            {$L.l5962}
                        </button>
                    </li>
                ),
                /** Request data access: can see the product, not query it */
                omit?.includes("request") ||
                !entity?.id ||
                $U.auth.can($A.permissions.productQuery, $A.scopes.products, entity) ||
                !$U.auth.can($A.permissions.productDetailsRead, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button onclick={() => m.route.set(`/access/requests?new=${entity.id}`)}>
                            <i class="vp:i-[hugeicons--key-01]" />
                            {$L.l5061}
                        </button>
                    </li>
                ),
                /** Request */
                omit?.includes("request") ||
                !$U.auth.can($A.permissions.productRequest, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(WorkflowRequest, {
                                    product: entity,
                                    callback: callbacks?.update,
                                })
                            }
                        >
                            <i class={$A.icons.ui.fileAdd} />
                            {$L.l163}
                        </button>
                    </li>
                ),
                /** Workflows */
                omit?.includes("workflows") ||
                !$U.auth.can($A.permissions.workflowsList, $A.scopes.workflows) ? undefined : (
                    <li>
                        {m(
                            m.route.Link,
                            {
                                href: $V.routes.list.workflows,
                                params: {
                                    product: entity.id,
                                },
                                target: "_blank",
                            },
                            <i class={$A.icons.ui.stamp} />,
                            $L.l014,
                        )}
                    </li>
                ),
            ],
            operations = [
                /** AI Chat */
                !$U.auth.can($A.permissions.productAIChat, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            data-ai-chat
                            onclick={() => {
                                const productId = Number(entity.id),
                                    annex: VPTypeAIChats.ChatAnnex = { source: { from: "product", entity } as any };
                                return $U.dialog.open(ThreadDrawer, {
                                    callbacks,
                                    annex,
                                    hub: {
                                        url: `${$V.api.hub.endpoints.chat}?productId=${productId}`,
                                    },
                                    payload: ({ transient, chunkAction, session }) => [
                                        {
                                            productId,
                                            sessionId: session,
                                            message: chunkAction?.prompt || transient.html,
                                            // deep research: a planned, multi-step analysis (chosen in the input's + menu)
                                            mode: annex.research ? "research" : undefined,
                                        },
                                    ],
                                });
                            }}
                        >
                            <i class={$A.icons.ui.aiGenerate} />
                            <span>{$L.l467}</span>
                        </button>
                    </li>
                ),
                /** Explorer */
                omit?.includes("explorer") ||
                !$U.auth.can($A.permissions.productQuery, $A.scopes.products, entity) ? undefined : (
                    <li>
                        {m(
                            m.route.Link,
                            {
                                href: $V.routes.list.explorer,
                                params: {
                                    from: "product",
                                    entity: entity.id,
                                },
                                onclick: () => ($V.routes.resolved.explorer = true),
                            },
                            <>
                                <i class={$A.icons.ui.codeFolder} />
                                {$L.l010}
                            </>,
                        )}
                    </li>
                ),
                /** Lineage */
                !$U.auth.can($A.permissions.productLineageRead, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(RepositoryLineage, {
                                    callbacks,
                                    source: { from: "product", entity },
                                })
                            }
                        >
                            <i class={$A.icons.ui.lineage} />
                            {$L.l161}
                        </button>
                    </li>
                ),
                /** Ontology (360) */
                !isKit360 ||
                !$U.auth.can($A.permissions.productOntologyRead, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(ProductOntology, {
                                    product: entity,
                                })
                            }
                        >
                            <i class={$A.icons.ui.relationship} />
                            {$L.l555}
                        </button>
                    </li>
                ),
            ],
            manage = [
                /** Certify */
                !isDraft ||
                omit?.includes("certify") ||
                !$U.auth.can($A.permissions.productCertify, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-success"
                            onclick={() =>
                                $U.dialog.open(ProductStage, {
                                    entity,
                                    status: "certified",
                                    callback: callbacks?.update,
                                })
                            }
                        >
                            <i class={$A.icons.ui.checkBadge} />
                            {$L.l408}
                        </button>
                    </li>
                ),
                /** Draft */
                isDraft ||
                omit?.includes("draft") ||
                !$U.auth.can($A.permissions.productDraft, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-base-content/82"
                            onclick={() =>
                                $U.dialog.open(ProductStage, {
                                    entity,
                                    status: "draft",
                                    callback: callbacks?.update,
                                })
                            }
                        >
                            <i class={$A.icons.ui.dashboardEdit} />
                            {$L.l403}
                        </button>
                    </li>
                ),
                /** Archive */
                !isCertified ||
                omit?.includes("archive") ||
                !$U.auth.can($A.permissions.productArchive, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-tertiary"
                            onclick={() =>
                                $U.dialog.open(ProductStage, {
                                    entity,
                                    status: "archived",
                                    callback: callbacks?.update,
                                })
                            }
                        >
                            <i class={$A.icons.ui.archive} />
                            {$L.l409}
                        </button>
                    </li>
                ),
                /** Edit */
                !$U.auth.can($A.permissions.productUpdate, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-primary"
                            onclick={() =>
                                $U.dialog.open(ProductUpsert, {
                                    entity,
                                    callback: callbacks?.update,
                                })
                            }
                        >
                            <i class={$A.icons.ui.edit} />
                            {$L.l044}
                        </button>
                    </li>
                ),
                /** Delete */
                !$U.auth.can($A.permissions.productDelete, $A.scopes.products, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-error"
                            onclick={() =>
                                $U.dialog.open(ListDelete, {
                                    callback: callbacks?.delete,
                                    title: $L.l006,
                                    field: "products",
                                    from: "product",
                                    entities: [entity],
                                    path: $V.api.endpoints.products.collection,
                                })
                            }
                        >
                            <i class={$A.icons.ui.delete} />
                            {$L.l045}
                        </button>
                    </li>
                ),
            ],
            options = $U.menuOptions([record, operations, workflow, manage]);
        return (
            !!options.length &&
            m(FloatingPopper, {
                options: { trigger: "hover", placement: "bottom-end", propagate },
                anchor: anchor || (
                    <button
                        disabled={!options.length}
                        class="vp:join-item vp:btn vp:btn-square vp:cursor-default vp:text-base vp:btn-sm"
                    >
                        <i class={$A.icons.ui.dotsThree} />
                    </button>
                ),
                content: (
                    <ul class="vp:sh-menu vp:text-smx" data-menu-compact={compact}>
                        {options}
                    </ul>
                ),
            })
        );
    },
};
