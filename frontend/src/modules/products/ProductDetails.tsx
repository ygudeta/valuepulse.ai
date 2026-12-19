import m from "mithril";
import { isProductCertified } from "@modules/products/ProductCondition";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { AccessNeeded, accessState } from "@modules/access/AccessNeeded";
import { ExpanderPanel } from "@elements/ExpanderPanel";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { UserProfile } from "@modules/users/UserProfile";
import { ProductProfile } from "@modules/products/ProductProfile";
import { ProductOntology } from "@modules/products/lazyProductOntology";
import { ProductCondition } from "@modules/products/ProductCondition";
import { DeprecationNotice } from "@modules/products/Trust";
import { RepositoryProfile } from "@modules/repositories/RepositoryProfile";
import { DepartmentProfile } from "@modules/company/DepartmentProfile";

interface ProductDetails {
    entity: VPTypeProducts.CompoundLight;
    state: VPTypeApp.ArchetypeState<VPTypeProducts.CompoundFull>;
    dialog: VPTypeApp.DialogAttributes;
    extras: {
        ontology: VPTypeApp.ArchetypeState<VPTypeProducts.OntologyEntitiesGraph>;
    };
}

export const ProductDetails: m.ClosureComponent<ProductDetails> = ({ attrs }) => {
    let ontologyExpanded = false,
        setOntologyMode = (mode: "simple" | "details") => {
            mode;
        };
    const { entity, state, extras } = attrs,
        ontologyState = extras.ontology;
    // the no-access view below says it plainly: no generic "no access" toast as well, and no uncaught rejection
    // (it surfaced as "pageerror: [object Object]")
    state.touched || state.get({ options: { background: true } }).catch(() => undefined);
    // can this person ask for access? The 403 and /access/data/state can disagree; the panel shows the Request button
    // only when the state allows it, so the sentence follows the same answer
    let access: { canRequest: boolean; state: string } | null | undefined;
    const checkAccess = () => {
        if (access !== undefined) return;
        access = null;
        accessState({ productId: entity.id })
            .then((r) => (access = { canRequest: !!r?.canRequest, state: r?.state ?? "" }))
            .catch(() => (access = { canRequest: false, state: "not-found" }))
            .finally(() => m.redraw());
    };
    return {
        view: () => {
            const product = state.data,
                ontology = ontologyState.data;
            if (!state.touched) return m(SkeletonRecord);
            // no access to the product: say so plainly, with the way to ask for it (not "Nothing to see here")
            if (!product && (state as any).error?.code == 403) {
                // the server's 403 says whether the product may be named and asked for ({error:"no_access", message, canRequest})
                const body = (state as any).error?.response ?? {};
                checkAccess();
                if (!access) return m(SkeletonRecord);
                // a request already sent (or access that ended) has its own panel; only a fresh ask says "below"
                const followUp = ["pending", "ended"].includes(access.state),
                    bodySays = body.error == "no_access" ? !!body.canRequest : undefined,
                    canRequest = bodySays !== false && (access.canRequest || followUp),
                    // the 403 allows a request the state endpoint doesn't know about: its own link to the request form
                    viaLink = !canRequest && bodySays === true && typeof body.requestUrl == "string" && body.requestUrl.startsWith("/"),
                    hint = !canRequest && !viaLink ? $L.l6781 : followUp ? $L.l6782 : $L.l6708;
                return (
                    <div data-product-no-access>
                        <h3>
                            <i class="vp:i-[hugeicons--square-lock-02]" />
                            {$L.l6707}
                        </h3>
                        <p>{typeof body.message == "string" && body.message ? `${body.message} ${hint}` : hint}</p>
                        {viaLink ? (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary vp:w-fit" onclick={() => m.route.set(body.requestUrl)}>
                                {$L.l5061}
                            </button>
                        ) : canRequest
                            ? m(AccessNeeded, { productId: body.productId ?? entity.id, inProduct: true, onok: () => state.get({ drop: true, options: { background: true } }).catch(() => undefined) })
                            : (
                                  <button type="button" class="vp:btn vp:btn-sm vp:w-fit" onclick={() => m.route.set("/products")}>
                                      {$L.l5216}
                                  </button>
                              )}
                    </div>
                );
            }
            if (!product) return m(NoData, { state });
            const { sla, kit, note, owner, status, approvals, certification, created, custodians, archival } = product;
            return (
                <div class="ProductDetails vp:sh-record-grid" data-details-max={attrs.dialog._screen?.max}>
                    {/** Deprecated: reason, date and "Use this instead" up front */}
                    {certification?.deprecated &&
                        m(DeprecationNotice, { deprecated: certification.deprecated, banner: true })}
                    <p>{note}</p>
                    {/** Ontology Graph */}
                    {kit == "360" &&
                        m(
                            ExpanderPanel,
                            {
                                onExpand: (isExpanded) => {
                                    ontologyExpanded = isExpanded;
                                    isExpanded || setOntologyMode("simple");
                                },
                                className: ontologyExpanded ? "DialogPanel" : undefined,
                            },
                            m(ProductOntology, {
                                state: extras.ontology,
                                product: entity as VPTypeProducts.ThreeSixtyLight,
                                onMount: (setMode) => (setOntologyMode = setMode),
                                resize: "reset",
                                isDialog: false,
                                free: true,
                                mini: !ontologyExpanded,
                                navigation: ontologyExpanded ? undefined : "right",
                            }),
                        )}
                    <table class="vp:sh-stats-table">
                        <tbody>
                            {/** Ontology Text */}
                            {kit == "360" && (
                                <tr>
                                    <th>{$L.l555}</th>
                                    <td class="vp:pb-8!">
                                        {ontology ? (
                                            <small class="vp:opacity-70">{ontology.description}</small>
                                        ) : (ontologyState as any).error?.code == 404 ? (
                                            <small class="vp:opacity-70">
                                                <i class="vp:i-[svg-spinners--90-ring-with-bg] vp:mr-1 vp:align-middle" />
                                                {$L.l6052}
                                            </small>
                                        ) : (
                                            <p class="vp:h-5 vp:skeleton"></p>
                                        )}
                                    </td>
                                </tr>
                            )}
                            {/** Condition */}
                            <tr>
                                <th>{$L.l040}</th>
                                <td>{m(ProductCondition, { entity: product, notice: false })}</td>
                            </tr>
                            {/** Status */}
                            <tr>
                                <th>{$L.l351}</th>
                                <td>
                                    {status == "active" ? (
                                        <span>
                                            <i class={`${$A.icons.ui.checkCircle} vp:text-primary`} />
                                            {$L.l485}
                                        </span>
                                    ) : status == "disabled" ? (
                                        <span>
                                            <i class={`${$A.icons.ui.banCircle} vp:opacity-50`} />
                                            {$L.l077}
                                        </span>
                                    ) : status == "deleted" ? (
                                        <span>
                                            <i class={`${$A.icons.ui.trashOff} vp:text-error`} />
                                            {$L.l144}
                                        </span>
                                    ) : null}
                                </td>
                            </tr>
                            {/** Approval */}
                            <tr>
                                <th>{$L.l327}</th>
                                <td>
                                    <span class="vp:mb-3">
                                        <i class={$A.icons.ui.clockCircle} />
                                        {/* no product-level SLA is set by the form: the contract is the approval
                                            chain's hours (tiers run one after another), not "0" */}
                                        <b>
                                            {sla ||
                                                (approvals ?? []).reduce((n: number, a: any) => n + (Number(a?.sla) || 0), 0)}
                                        </b>
                                        {$L.l202}
                                    </span>
                                </td>
                            </tr>
                            {/** Repository */}
                            {kit == "asset" && (
                                <tr>
                                    <th>{$L.l042}</th>
                                    <td>
                                        <div class="vp:grid vp:gap-3 vp:pb-3">
                                            {m(RepositoryProfile, {
                                                entity: product.repository,
                                                profile: {
                                                    link: true,
                                                    bold: true,
                                                    alternate: true,
                                                    className: "vp:text-primary vp:hover:text-info!",
                                                },
                                            })}
                                            <small class="vp:opacity-70">{product.repository.note}</small>
                                            <div class="vp:breadcrumbs vp:p-0 vp:font-mono">
                                                <ul class="vp:rounded-md vp:border vp:border-ash/13 vp:bg-ash/3 vp:px-3 vp:py-1 vp:text-smx vp:text-ash">
                                                    {product.repository.path?.split(".").map((segment) => (
                                                        <li>{segment}</li>
                                                    ))}
                                                </ul>
                                            </div>
                                        </div>
                                    </td>
                                </tr>
                            )}
                            {/** Assets */}
                            {kit == "360" && (
                                <tr>
                                    <th>
                                        {$L.l169} <b>({product.assets.length})</b>
                                    </th>
                                    <td>
                                        <div class="vp:grid vp:gap-4 vp:pb-3">
                                            {product.assets.map((asset) => m(ProductProfile, { entity: asset }))}
                                        </div>
                                    </td>
                                </tr>
                            )}
                            {/** Department (Domain) */}
                            <tr>
                                <th>{$L.l094}</th>
                                <td>{product.department && m(DepartmentProfile, { entity: product.department })}</td>
                            </tr>
                            {/** Owners */}
                            <tr>
                                <th>
                                    {$L.l501} <b>({custodians.length})</b>
                                </th>
                                <td>
                                    <div class="vp:grid vp:gap-4 vp:pb-3">
                                        {custodians.map((custodian) => m(UserProfile, { entity: custodian }))}
                                    </div>
                                </td>
                            </tr>
                            {/** Approvers */}
                            <tr>
                                <th>
                                    {$L.l502} <b>({approvals.length})</b>
                                </th>
                                <td>
                                    <ul class="vp:grid vp:gap-4 vp:pb-3">
                                        {approvals.map(({ signatory, sla }) => (
                                            <li class="vp:flex vp:justify-between vp:gap-4">
                                                {m(UserProfile, { entity: signatory })}
                                                <span>
                                                    <b>{sla || 0}</b> {$L.l216}
                                                </span>
                                            </li>
                                        ))}
                                    </ul>
                                </td>
                            </tr>
                            {/** Timeline */}
                            <tr>
                                <th>{$L.l194}</th>
                                <td>
                                    <ul class="vp:sh-timeline">
                                        {/** Draft */}
                                        <li>
                                            <div>
                                                <span>{$U.date.local(created)}</span>
                                                <small
                                                    class="vp:sh-status-badge"
                                                    style={`--color: var(${$A.safe.color("flag", "draft")});`}
                                                >
                                                    {$A.safe.label("status", "draft")}
                                                </small>
                                            </div>
                                            <small>{note}</small>
                                            {m(UserProfile, { entity: owner, profile: { mini: true } })}
                                        </li>
                                        {/** Certification */}
                                        {/* only a real certification (the API sends { status: "pending" } otherwise) */}
                                        {certification && isProductCertified(certification) && (
                                            <li>
                                                <div>
                                                    <span>{$U.date.local(certification.created)}</span>
                                                    <small
                                                        class="vp:sh-status-badge"
                                                        style={`--color: var(${$A.safe.color("flag", "certified")});`}
                                                    >
                                                        {$A.safe.label("status", "certified")}
                                                    </small>
                                                </div>
                                                <small>{certification.note}</small>
                                                {m(UserProfile, {
                                                    entity: certification?.owner,
                                                    profile: { mini: true },
                                                })}
                                            </li>
                                        )}
                                        {/** Archival */}
                                        {archival && (
                                            <li>
                                                <div>
                                                    <span>{$U.date.local(archival.created)}</span>
                                                    <small
                                                        class="vp:sh-status-badge"
                                                        style={`--color: var(${$A.safe.color("flag", "archived")});`}
                                                    >
                                                        {$A.safe.label("status", "archived")}
                                                    </small>
                                                </div>
                                                <small>{archival.note}</small>
                                                {m(UserProfile, {
                                                    entity: archival.owner,
                                                    profile: { mini: true },
                                                })}
                                            </li>
                                        )}
                                    </ul>
                                </td>
                            </tr>
                        </tbody>
                    </table>
                </div>
            );
        },
    };
};
