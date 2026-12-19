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
import { ProductDeprecate } from "@modules/products/ProductDeprecate";
import { ProductUpsert } from "@modules/products/ProductUpsert";
import { ProductRecords } from "@modules/products/ProductRecords";
import { ProductOntology } from "@modules/products/lazyProductOntology";
import { WorkflowRequest } from "@modules/workflows/WorkflowRequest";
import { RepositoryLineage } from "@modules/repositories/lazyRepositoryLineage";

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
        | "deprecate"
        | "request"
        | "certify"
        | "draft"
        | "archive"
    >;
}

export const ProductOptions: m.Component<ProductOptions> = {
    view: ({ attrs: { entity, anchor, omit, compact, callbacks, propagate } }) => {
        /**
         * The server sends this person's effective permissions on the product (role + grants + general access).
         * Trust them when present: role-wide keys alone made Edit/Certify/Delete show on products the person
         * can't even open. Rows without the list (other endpoints) keep the role-based check.
         */
        const entityKeys = (entity as any)?.permissions as Array<{ key: string }> | undefined,
            can = (key: string) =>
                entityKeys?.length
                    ? entityKeys.some((p) => p.key == key)
                    : $U.auth.can(key, $A.scopes.products, entity);
        // an archived product keeps its certification record, so check archival first: otherwise an
        // archived product still offered Archive (status "archived" counts as archived too)
        const isArchived = !!entity.archival || String((entity as any).status ?? "").toLowerCase() == "archived",
            isCertified = !isArchived && isProductCertified(entity.certification),
            isDraft = !(isCertified || isArchived),
            isKit360 = entity.kit == "360",
            record = [
                /** Details */
                omit?.includes("details") ||
                !can($A.permissions.productDetailsRead) ? undefined : (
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
                !can($A.permissions.productGlossaryRead) ? undefined : (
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
                !can($A.permissions.productInsightsRead) ? undefined : (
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
                !can($A.permissions.productSemanticsRead) ? undefined : (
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
                !can($A.permissions.productPermissionsList) ? undefined : (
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
                !can($A.permissions.productAuditRead) ? undefined : (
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
                !can($A.permissions.productOntologyRead) ? undefined : (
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
                // anyone who can find the product but not query it may ask (no need to open it first)
                can($A.permissions.productQuery) ? undefined : (
                    <li>
                        <button onclick={() => m.route.set(`/access/requests?new=${entity.id}`)}>
                            <i class="vp:i-[hugeicons--key-01]" />
                            {$L.l5061}
                        </button>
                    </li>
                ),
                /** Request */
                omit?.includes("request") ||
                !can($A.permissions.productRequest) ? undefined : (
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
                !can($A.permissions.productAIChat) ? undefined : (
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
                                            // "Certified sources only": this question's toggle (the company default can force it on or off)
                                            certifiedOnly: !!annex.certified,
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
                !can($A.permissions.productQuery) ? undefined : (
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
                !can($A.permissions.productLineageRead) ? undefined : (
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
                !can($A.permissions.productOntologyRead) ? undefined : (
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
                !can($A.permissions.productCertify) ? undefined : (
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
                !can($A.permissions.productDraft) ? undefined : (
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
                !can($A.permissions.productArchive) ? undefined : (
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
                /** Deprecate / Restore: the same right as certifying (productCertify), never for an archived product */
                isArchived || omit?.includes("deprecate") || !can($A.permissions.productCertify) ? undefined : (
                    <li>
                        <button
                            data-deprecate-action={entity.certification?.deprecated ? "restore" : "deprecate"}
                            class="vp:text-warning"
                            onclick={() =>
                                $U.dialog.open(ProductDeprecate, {
                                    entity,
                                    mode: entity.certification?.deprecated ? "restore" : "deprecate",
                                    callback: callbacks?.update,
                                })
                            }
                        >
                            <i class="vp:i-[solar--danger-triangle-bold-duotone]" />
                            {entity.certification?.deprecated ? $L.l14233 : $L.l14232}
                        </button>
                    </li>
                ),
                /** Edit */
                !can($A.permissions.productUpdate) ? undefined : (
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
                !can($A.permissions.productDelete) ? undefined : (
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
