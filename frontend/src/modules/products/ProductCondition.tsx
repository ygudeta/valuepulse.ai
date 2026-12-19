import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { DeprecationNotice, UsageLine } from "@modules/products/Trust";

/**
 * Whether a product is certified. The API sends { status: "pending" } for a product never certified, so the object
 * alone means nothing: the status says "certified", or (older records) there is no status but a certification date.
 */
export const isProductCertified = (certification?: any) =>
    !!certification &&
    (certification.status
        ? String(certification.status).toLowerCase() == "certified"
        : !!(certification.created || certification.at));

/** The lifecycle (Certified, Draft, Archived), and the trust signals beside it: Deprecated with its reason and
 *  replacement, and use over the last 30 days as counts. */
export const ProductCondition: m.Component<{ entity: VPTypeProducts.CompoundLight; usage?: boolean; notice?: boolean }> = {
    view: ({ attrs: { entity, usage = true, notice = true } }) => (
        <>
            {m(Lifecycle, { entity })}
            {notice && entity.certification?.deprecated && m(DeprecationNotice, { deprecated: entity.certification.deprecated })}
            {usage && entity.usage && m(UsageLine, { usage: entity.usage })}
        </>
    ),
};

const Lifecycle: m.Component<{ entity: VPTypeProducts.CompoundLight }> = {
    view: ({
        attrs: {
            entity: { archival, certification },
        },
    }) =>
        archival ? (
            /** Archived */
            <span>
                <i class={`${$A.icons.ui.archiveBold} vp:text-tertiary`} />
                {$L.l143}
            </span>
        ) : isProductCertified(certification) ? (
            /** Certified */
            <span>
                <i class={`${$A.icons.ui.rosetteBoldCheck} vp:text-success`} />
                {$L.l141}
            </span>
        ) : (
            /** Draft */
            <span>
                <i class={`${$A.icons.ui.rosetteBold} vp:opacity-20`} />
                {$L.l403}
            </span>
        ),
};
