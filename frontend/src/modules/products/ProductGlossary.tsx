import m from "mithril";
import { safeHtml } from "@core/html";
import * as Marked from "marked";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { EditorText } from "@elements/EditorText";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { GlossaryCertifyDialog, glossaryState } from "./ProductGlossaryCertify";

interface ProductGlossary {
    entity: VPTypeProducts.CompoundLight;
    state: VPTypeApp.ArchetypeState<VPTypeProducts.Glossary>;
    dialog: VPTypeApp.DialogAttributes;
}

/** Speed-dial labels act like their button (people click the word, not only the round icon). */
const clickNext = (e: Event) => ((e.currentTarget as HTMLElement).nextElementSibling as HTMLElement | null)?.click();

/** Who wrote the current version, whether it is certified, and what the AI held back for a person to accept. */
const GlossaryGovernanceStrip: m.Component<{ entity: VPTypeProducts.CompoundLight; state: ProductGlossary["state"] }> = {
    view: ({ attrs: { entity, state } }) => {
        const glossary: any = state.data,
            g = glossary?.governance ?? {},
            cert = glossaryState(g),
            me = String(glossary?.me ?? ""),
            assignedToMe = !!g.request && String(g.request.reviewerId) == me,
            label = {
                certified: $L.l1433.replace("%v%", String(g.certified?.version ?? "")),
                stale: $L.l1434,
                requested: assignedToMe ? $L.l1435 : $L.l1436,
                draft: $L.l1437,
            }[cert],
            open = () =>
                $U.dialog.open(GlossaryCertifyDialog, {
                    product: { id: entity.id, name: entity.name, owner: (entity as any).owner },
                    glossary,
                    onChange: (data: any) => ((state.data = data), m.redraw()),
                    _screen: { size: "small" },
                } as any);
        return (
            <div data-glossary-gov>
                <button type="button" class="BoardTrust" data-state={cert} onclick={open} title={$L.l1426}>
                    <i
                        class={
                            cert == "certified"
                                ? "vp:i-[tabler--rosette-discount-check-filled]"
                                : cert == "stale"
                                  ? "vp:i-[tabler--alert-triangle]"
                                  : cert == "requested"
                                    ? "vp:i-[tabler--hourglass]"
                                    : "vp:i-[tabler--rosette]"
                        }
                    />
                    {label}
                </button>
                <span data-glossary-meta>
                    v{g.version || 1}
                    {g.edited ? ` · ${$L.l1438.replace("%by%", g.updatedBy || "—")}` : g.source ? ` · ${$L.l1439}` : ""}
                    {g.updatedAt && ` · ${$U.date.humanized(g.updatedAt)}`}
                </span>
                <span />
                <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" onclick={open}>
                    {cert == "draft" || cert == "stale" ? $L.l1333 : cert == "requested" && assignedToMe ? $L.l1383 : $L.l1426}
                </button>
            </div>
        );
    },
};

export const ProductGlossary: m.ClosureComponent<ProductGlossary> = ({ attrs }) => {
    let isComposing = false,
        previewSuggestion = false,
        generated = null as null | VPTypeProducts.Glossary;
    const { state, entity, dialog } = attrs;
    state.touched || state.get();
    let generateError = "";
    /** Saved by the server: replaced when no person owns it yet, otherwise held back as a suggestion. */
    const generate = () => {
        generateError = "";
        return $U.http
            .query({
                url: $V.api.endpoints.products.glossaryGenerate,
                method: "POST",
                status: dialog._status,
                params: { id: entity.id, kit: entity.kit },
                // the reason is shown on the page, in plain words; no error popup
                background: true,
            } as any)
            .then((response) => {
                const data: any = response?.data || response;
                const suggested = !!data?.governance?.suggestion;
                state.data = data;
                previewSuggestion = suggested;
                $U.toast.open({ type: "success", message: suggested ? $L.l1448 : $L.l1449 });
            })
            .catch((e: any) => {
                // a reason the person can act on (e.g. the table has no rows) is shown where they asked
                generateError = e?.response?.message || e?.response?.error || $L.l1450;
            })
            .finally(() => m.redraw());
    };
    const decide = (action: "accept" | "dismiss") =>
        $U.http
            .query({
                method: "POST",
                url: $V.api.endpoints.products.glossarySuggestion,
                params: { id: entity.id },
                body: { action },
                status: dialog._status,
            } as any)
            .then((response: any) => {
                state.data = response?.data || response;
                previewSuggestion = false;
                $U.toast.open({ type: "success", message: action == "accept" ? $L.l1440 : $L.l1441 });
            });
    return {
        view: () => {
            const glossary = state.data;
            if (!state.touched) return m(SkeletonRecord);
            if (!glossary) return m(NoData, { state });
            return (
                <div class="ProductGlossary vp:sh-record-grid">
                    {isComposing ? (
                        m(EditorText, {
                            disabled: dialog._status?.busy,
                            content: Marked.parse(generated?.content || glossary.content, { async: false }),
                            controls: (editor) => (
                                <div>
                                    {/** Cancel */}
                                    <button
                                        data-editor-cancel
                                        onclick={() => {
                                            isComposing = false;
                                            generated = null;
                                        }}
                                    >
                                        {$L.l080}
                                    </button>
                                    {/** Save */}
                                    <button
                                        data-editor-save
                                        class={generated ? "vp:sh-action-gradient" : undefined}
                                        onclick={() =>
                                            $U.http
                                                .query({
                                                    body: { content: editor.getHTML() },
                                                    method: "PUT",
                                                    url: $V.api.endpoints.products.glossary,
                                                    params: { id: entity.id },
                                                    status: dialog._status,
                                                })
                                                .then((response) => {
                                                    state.data = response?.data || response;
                                                    isComposing = false;
                                                    generated = null;
                                                })
                                        }
                                    >
                                        <i class={dialog._status?.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                        {$L.l047}
                                    </button>
                                </div>
                            ),
                        })
                    ) : !glossary.content?.trim() ? (
                        /** Nothing written yet: say so and offer the two ways to start (no certification without content) */
                        <div data-glossary-empty>
                            <i class="vp:i-[tabler--book-2]" />
                            <b>{$L.l1451}</b>
                            <p>{$L.l1452}</p>
                            {generateError && (
                                <p data-glossary-error role="alert">
                                    <i class="vp:i-[tabler--alert-triangle]" />
                                    <span>{generateError}</span>
                                </p>
                            )}
                            <div>
                                {$U.auth.can($A.permissions.productGlossaryUpdate, $A.scopes.products) && (
                                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (isComposing = true)}>
                                        <i class="vp:i-[tabler--pencil]" />
                                        {$L.l1453}
                                    </button>
                                )}
                                {$U.auth.can($A.permissions.productGlossaryGenerate, $A.scopes.products) && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-sm vp:btn-primary"
                                        disabled={dialog._status?.busy}
                                        onclick={generate}
                                    >
                                        <i class={dialog._status?.busy ? $A.icons.ui.spinnerRing : "vp:i-[tabler--sparkles]"} />
                                        {$L.l1454}
                                    </button>
                                )}
                            </div>
                        </div>
                    ) : (
                        <>
                            {m(GlossaryGovernanceStrip, { entity, state })}
                            {generateError && (
                                <p data-glossary-error role="alert">
                                    <i class="vp:i-[tabler--alert-triangle]" />
                                    <span>{generateError}</span>
                                </p>
                            )}
                            {/** The AI's update, held back because a person owns this glossary */}
                            {(glossary as any).governance?.suggestion && (
                                <div data-glossary-suggestion>
                                    <p>
                                        <i class="vp:i-[tabler--bulb]" />
                                        <span>
                                            <b>{$L.l1442}</b>
                                            <small>
                                                {$L.l1443.replace(
                                                    "%why%",
                                                    (glossary as any).governance.suggestion.reason || $L.l1422,
                                                )}{" "}
                                                · {$U.date.humanized((glossary as any).governance.suggestion.at)}
                                            </small>
                                        </span>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-xs vp:btn-ghost"
                                            onclick={() => (previewSuggestion = !previewSuggestion)}
                                        >
                                            {previewSuggestion ? $L.l1444 : $L.l1445}
                                        </button>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-xs vp:btn-ghost"
                                            disabled={dialog._status?.busy}
                                            onclick={() => decide("dismiss")}
                                        >
                                            {$L.l1446}
                                        </button>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-xs vp:btn-primary"
                                            disabled={dialog._status?.busy}
                                            onclick={() => decide("accept")}
                                        >
                                            {$L.l1447}
                                        </button>
                                    </p>
                                    {previewSuggestion && (
                                        <div class="vp:sh-prose" data-glossary-preview>
                                            {m.trust(
                                                safeHtml(Marked.parse((glossary as any).governance.suggestion.content, { async: false })),
                                            )}
                                        </div>
                                    )}
                                </div>
                            )}
                            {/** Content */}
                            <div class="vp:sh-prose" data-glossary-rendered>
                                {m.trust(safeHtml(Marked.parse(glossary.content, { async: false })))}
                            </div>
                            {/* FAB */}
                            <fieldset disabled={dialog._status?.busy} class="vp:fab">
                                {/** Open */}
                                <button tabindex="0" class="vp:btn vp:btn-circle vp:btn-lg vp:btn-primary">
                                    <i
                                        class={
                                            dialog._status?.busy
                                                ? `${$A.icons.ui.spinnerRing} vp:sh-bg-gradient-linear vp:text-lg`
                                                : `${$A.icons.ui.bookEdit} vp:text-base`
                                        }
                                    />
                                </button>
                                {/** Close */}
                                <div class="vp:fab-close">
                                    <span class="vp:btn vp:btn-circle vp:text-xs vp:btn-lg vp:btn-neutral">✕</span>
                                </div>
                                {/** Print */}
                                <div>
                                    <span class="vp:cursor-pointer vp:rounded-md vp:bg-base-100 vp:px-1.5 vp:text-ash" onclick={clickNext}>{$L.l503}</span>
                                    <button
                                        class="vp:btn vp:btn-circle vp:btn-lg"
                                        onclick={(event: Event) =>
                                            $U.export.print(
                                                (event.target as HTMLButtonElement)
                                                    .closest(".ProductGlossary")
                                                    ?.querySelector("[data-glossary-rendered]"),
                                                `${entity.name} - ${$L.l217} - ${Date.now()}`,
                                            )
                                        }
                                    >
                                        <i class={`${$A.icons.ui.printer} vp:text-base`} />
                                    </button>
                                </div>
                                {/** Compose */}
                                {$U.auth.can($A.permissions.productGlossaryUpdate, $A.scopes.products) && (
                                    <div>
                                        <span class="vp:cursor-pointer vp:rounded-md vp:bg-base-100 vp:px-1.5 vp:text-ash" onclick={clickNext}>
                                            {$L.l319}
                                        </span>
                                        <button
                                            class="vp:btn vp:btn-circle vp:btn-lg"
                                            onclick={() => (isComposing = true)}
                                        >
                                            <i class={`${$A.icons.ui.penTool} vp:text-base`} />
                                        </button>
                                    </div>
                                )}
                                {/** Generate */}
                                {$U.auth.can($A.permissions.productGlossaryGenerate, $A.scopes.products) && (
                                    <div>
                                        <span class="vp:cursor-pointer vp:rounded-md vp:bg-base-100 vp:px-1.5 vp:text-ash" onclick={clickNext}>
                                            {$L.l318}
                                        </span>
                                        <button
                                            class="vp:btn vp:btn-circle vp:btn-lg"
                                            onclick={generate}
                                        >
                                            <i
                                                class={`${dialog._status?.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.aiText} vp:sh-bg-gradient-linear vp:text-base`}
                                            />
                                        </button>
                                    </div>
                                )}
                            </fieldset>
                        </>
                    )}
                </div>
            );
        },
    };
};
