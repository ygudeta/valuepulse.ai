import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { FormTextarea } from "@elements/FormTextarea";
import { FormInput } from "@elements/FormInput";
import { EntityPick } from "@elements/EntityPick";
import { ProductProfile } from "@modules/products/ProductProfile";
import { DeprecationNotice, usageText } from "@modules/products/Trust";

interface ProductDeprecate extends VPTypeApp.DialogAttributes {
    entity: VPTypeProducts.CompoundLight;
    /** "deprecate" (default) or "restore" (removes the deprecation) */
    mode?: "deprecate" | "restore";
    callback?: () => void;
}

type Detail = {
    signals?: { usage: VPTypeProducts.Usage; deprecated?: VPTypeProducts.Deprecation | null };
    canDeprecate?: boolean;
    canRestore?: boolean;
    boards?: Array<{ key: string; name: string; route: string }> | null;
};

/**
 * Deprecate (reason, retire date and replacement, all required) or Restore an asset. Shows what still uses it, as
 * counts and the boards the person may open, before they confirm. Needs the same right as certifying.
 */
export const ProductDeprecate: m.ClosureComponent<ProductDeprecate> = ({ attrs }) => {
    const { entity } = attrs,
        restore = attrs.mode == "restore",
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        submit = { busy: false },
        payload = { reason: "", retireOn: "", replacement: null as any },
        picks = {} as Record<string, any>;
    let detail: Detail | null = null,
        failed = false;
    $U.http
        .query({ method: "GET", url: `/catalog/trust/${entity.id}`, background: true } as any)
        .then((r: any) => ((detail = r?.data ?? r), m.redraw()))
        .catch(() => ((failed = true), m.redraw()));
    const url = `/catalog/trust/${entity.id}/${restore ? "restore" : "deprecate"}`,
        save = () =>
            $U.http
                .query({
                    method: "POST",
                    url,
                    body: restore
                        ? {}
                        : {
                              reason: payload.reason.trim(),
                              retireOn: payload.retireOn || null,
                              replacementId: payload.replacement?.id ? Number(payload.replacement.id) : null,
                          },
                    status: submit,
                } as any)
                .then(() => {
                    $U.toast.open({ type: "success", message: entity.name + " : " + (restore ? $L.l14247 : $L.l14248) });
                    $U.dialog.close(attrs);
                    attrs.callback?.();
                })
                .catch((e: any) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l14249 }));
    dialog._screen.size = "tiny";
    return {
        view: () => {
            const busy = attrs._status?.busy || submit.busy,
                title = restore ? $L.l14233 : $L.l14232,
                usage = detail?.signals?.usage;
            return (
                <article data-deprecate-dialog>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{title}</h3>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={busy} class="vp:sh-record-grid">
                        {m(ProductProfile, { entity })}
                        {restore ? (
                            <>
                                {entity.certification?.deprecated &&
                                    m(DeprecationNotice, { deprecated: entity.certification.deprecated })}
                                <p class="vp:text-sm vp:opacity-80">{$L.l14246}</p>
                            </>
                        ) : (
                            <>
                                {/* what still uses it, before they confirm */}
                                <section data-deprecate-usage>
                                    <h4 class="vp:font-semibold">{$L.l14240}</h4>
                                    {usage ? (
                                        <p data-deprecate-usage-counts>
                                            {usage.queries + usage.boards + usage.people == 0
                                                ? $L.l14254.replace("%days%", String(usage.days ?? 30))
                                                : usageText(usage)}
                                        </p>
                                    ) : failed ? null : (
                                        <p class="vp:opacity-60">…</p>
                                    )}
                                    {detail?.boards && detail.boards.length > 0 && (
                                        <>
                                            <small class="vp:opacity-70">{$L.l14242}</small>
                                            <ul data-deprecate-boards>
                                                {detail.boards.map((b) => (
                                                    <li>
                                                        <a href={b.route} target="_blank" rel="noopener">
                                                            {b.name}
                                                        </a>
                                                    </li>
                                                ))}
                                            </ul>
                                            <small class="vp:opacity-60">{$L.l14243}</small>
                                        </>
                                    )}
                                </section>
                                {m(FormTextarea, { title: $L.l14237, required: true, target: payload, field: "reason" })}
                                {m(FormInput, { type: "date", title: $L.l14238, required: true, target: payload, field: "retireOn" })}
                                {m(EntityPick, {
                                    title: $L.l14239,
                                    placeholder: $L.l14250,
                                    required: true,
                                    store: picks,
                                    path: $V.api.endpoints.products.collection,
                                    params: { rank: "trust" },
                                    from: "product",
                                    target: payload,
                                    field: "replacement",
                                    disable: (p: any) => String(p.id) == String(entity.id),
                                })}
                            </>
                        )}
                    </fieldset>
                    <footer class={busy ? "vp:skeleton" : undefined}>
                        <button
                            data-deprecate-confirm
                            disabled={busy || (!restore && (!payload.reason.trim() || !payload.retireOn || !payload.replacement?.id))}
                            class="vp:btn vp:btn-warning vp:ml-auto"
                            onclick={save}
                        >
                            {title}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
