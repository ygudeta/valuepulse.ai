import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";

/**
 * Whether a product is certified. The API sends { status: "pending" } for a product never certified, so the object
 * alone means nothing: the status says "certified", or (older records) there is no status but a certification date.
 */
export const isProductCertified = (certification?: any) =>
    !!certification &&
    (certification.status
        ? String(certification.status).toLowerCase() == "certified"
        : !!(certification.created || certification.at));

export const ProductCondition: m.Component<{ entity: VPTypeProducts.CompoundLight }> = {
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
