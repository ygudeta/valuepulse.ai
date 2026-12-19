import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { DialogControls } from "@elements/DialogControls";
import { PermissionsList } from "@elements/PermissionsList";
import { ProductProfile } from "@modules/products/ProductProfile";
import { ProductOptions } from "@modules/products/ProductOptions";
import { ProductDetails } from "@modules/products/ProductDetails";
import { ProductGlossary } from "@modules/products/ProductGlossary";
import { ProductInsights } from "@modules/products/ProductInsights";
import { ProductAnswerInsights } from "@modules/products/ProductAnswerInsights";
import { AccessNeeded, accessState } from "@modules/access/AccessNeeded";

/**
 * The Insights tab, checked with the server first (the drawer may open from a link without the product's own
 * permissions): people who can read the data see the insights; others see what it is and how to get access.
 */
const ProductInsightsGate: m.ClosureComponent<{
    entity: VPTypeProducts.CompoundLight;
    state: any;
    dialog: any;
    extras: any;
}> = ({ attrs }) => {
    let can: boolean | null = null;
    accessState({ productId: attrs.entity.id })
        .then((r) => (can = r.canRead || r.state == "ok"))
        .catch(() => (can = true))
        .finally(() => m.redraw());
    return {
        view: ({ attrs: a }) =>
            can == null
                ? m("div", { class: "vp:min-h-40" })
                : can
                  ? m(ProductInsights as any, a)
                  : m(AccessNeeded, { productId: a.entity.id, inProduct: true }),
    };
};
import { ProductSemantics } from "@modules/products/ProductSemantics";

interface ProductRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeProducts.CompoundLight;
    tab?: "details" | "glossary" | "insights" | "answerQuality" | "semantics" | "decisions" | "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const ProductRecords: m.ClosureComponent<ProductRecords> = ({ attrs }) => {
    const canInsights = $U.auth.can($A.permissions.productInsightsRead, $A.scopes.products, attrs.entity);
    const { entity } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        status = attrs._status,
        sections = {
            details: {
                fallback: true,
                label: $L.l041,
                icon: $A.icons.ui.note,
                component: ProductDetails,
                state: $U.http.document({
                    status,
                    path: $V.api.isProto
                        ? entity.kit == "360"
                            ? $V.api.endpoints.products[360]
                            : $V.api.endpoints.products.document
                        : $V.api.endpoints.products.document,
                    params: { id: entity.id },
                    // no toast: a refused product (403) shows the "no access" panel in the tab instead
                    options: { background: true },
                }),
                extras: {
                    ontology: $U.http.document({
                        // no shared dialog status: a 404 while drafting must not mark the dialog as failed
                        path: $V.api.endpoints.products.ontology,
                        params: { id: entity.id },
                        // a new 360's ontology is still being drafted (404 "no active ontology"): not an error,
                        // so no toast; ProductDetails says it is being drafted
                        options: { background: true },
                    }),
                },
                allowed: $U.auth.can($A.permissions.productDetailsRead, $A.scopes.products, entity),
            },
            glossary: {
                label: $L.l217,
                icon: $A.icons.ui.bookOpen,
                component: ProductGlossary,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.products.glossary,
                    params: { id: entity.id },
                }),
                // trust the server's per-product permission list when present (role + grants + general access),
                // like ProductOptions: role-wide keys alone showed the tab to people the API now refuses
                allowed: (entity as any)?.permissions?.length
                    ? (entity as any).permissions.some((p: { key: string }) => p.key == $A.permissions.productGlossaryRead)
                    : $U.auth.can($A.permissions.productGlossaryRead, $A.scopes.products, entity),
            },
            insights: {
                label: $L.l164,
                // people who can find the product but not read its data see the tab locked, with how to get access
                icon: canInsights ? $A.icons.ui.chartHistogram : "vp:i-[hugeicons--square-lock-02]",
                component: ProductInsightsGate,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.products.insights,
                    params: { id: entity.id },
                }),
                allowed: canInsights || $U.auth.can($A.permissions.productDetailsRead, $A.scopes.products, entity),
                size: "large",
            },
            // what people ask and where answers fall short: only for people who manage the product (the API checks too)
            answerQuality: {
                label: $L.l13100,
                icon: $A.icons.ui.chartHistogram,
                component: ProductAnswerInsights,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.products.glossary,
                    params: { id: entity.id },
                    options: { background: true },
                }),
                allowed: $U.auth.can($A.permissions.productUpdate, $A.scopes.products, entity),
                size: "large",
            },
            semantics: {
                label: $L.l441,
                icon: $A.icons.ui.database,
                component: ProductSemantics,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.products.semantics,
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.productSemanticsRead, $A.scopes.products, entity),
                size: "mega",
            },
            permissions: {
                label: $L.l092,
                icon: $A.icons.ui.key,
                component: PermissionsList,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.products.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "product",
                    scope: $A.scopes.products,
                    create: $A.permissions.productPermissionCreate,
                    update: $A.permissions.productPermissionUpdate,
                    delete: $A.permissions.productPermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.productPermissionsList, $A.scopes.products, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.products.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "product" },
                allowed: $U.auth.can($A.permissions.productAuditRead, $A.scopes.products, entity),
            },
        } as DialogTabs["sections"],
        current = {
            state: null,
            component: null,
            extras: null,
        },
        callbacks = {
            update: () => {
                sections.details.state.get(); //Update self
                attrs.callbacks?.update?.(); //Update incoming
            },
            delete: () => {
                $U.dialog.close(attrs); //Close dialog
                attrs.callbacks?.delete?.(); //Delete incoming
            },
        };
    /** Set dialog parameters. */
    dialog._screen.controls = true;
    dialog._screen.mode = "drawer";

    return {
        view: () => {
            const { component, state, extras } = current;
            return (
                <article>
                    <header class="vp:px-0!">
                        {m(ProductProfile, {
                            entity,
                            profile: {
                                bold: true,
                                link: false,
                                tooltip: "left",
                                className: "vp:text-sm vp:mr-auto vp:ml-5",
                            },
                        })}
                        {m(ProductOptions, {
                            entity,
                            omit: Object.keys(sections) as ProductOptions["omit"],
                            callbacks,
                        })}
                        {m(DialogControls, {
                            dialog: attrs,
                            join: true,
                            className: "vp:mr-5",
                        })}
                        {m(DialogTabs, { sections, dialog, current })}
                    </header>
                    <section class={`vp:flex vp:flex-col ${attrs.tab == "semantics" ? "vp:-mt-4" : ""}`.trim()}>
                        {component && state && m(component, { state, entity, dialog, extras })}
                    </section>
                </article>
            );
        },
    };
};
