import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";

/**
 * Glossary certification, the same flow as a dashboard's: whoever finishes the glossary asks a named reviewer
 * (business or technical); only that reviewer certifies or rejects it; the requester never certifies their own request.
 * A later edit marks the certification "changed since certified" until the new version is reviewed. Dashboards built
 * on the product read this ("Business definitions are certified" in their trust checks).
 */
type Action = "request" | "cancel" | "certify" | "reject" | "withdraw";
type Gov = {
    version?: number;
    edited?: boolean;
    source?: string;
    updatedAt?: string;
    updatedBy?: string;
    certified?: any;
    request?: any;
    suggestion?: { content: string; at: string; reason?: string };
    history?: Array<{ action: string; version: number; by?: string; at: string; note?: string }>;
};

/** "Certified v3" / "Changed since certified" / "Review requested" / "Not certified" */
export const glossaryState = (g?: Gov): "certified" | "stale" | "requested" | "draft" =>
    g?.certified ? (g.certified.stale ? "stale" : "certified") : g?.request ? "requested" : "draft";

export const certifyGlossary = (productId: any, body: Record<string, any>) =>
    $U.http.query({
        method: "POST",
        url: $V.api.endpoints.products.glossaryCertify,
        params: { id: productId },
        body,
        error: (e: any) => e?.response?.error ?? e?.error ?? $L.l104,
    } as any);

const EVENT: Record<string, [string, string]> = {
    generated: ["vp:i-[tabler--sparkles]", $L.l1420],
    edited: ["vp:i-[tabler--pencil]", $L.l1421],
    suggested: ["vp:i-[tabler--bulb]", $L.l1422],
    accepted: ["vp:i-[tabler--check]", $L.l1423],
    dismissed: ["vp:i-[tabler--x]", $L.l1424],
    requested: ["vp:i-[tabler--send]", $L.l1326],
    certified: ["vp:i-[tabler--rosette-discount-check-filled]", $L.l1280],
    rejected: ["vp:i-[tabler--ban]", $L.l1328],
    cancelled: ["vp:i-[tabler--x]", $L.l1327],
    withdrawn: ["vp:i-[tabler--rosette-discount-off]", $L.l1329],
};

interface GlossaryCertifyDialog extends VPTypeApp.DialogAttributes {
    product: { id: any; name: string; owner?: any };
    /** the glossary response (content, governance, reviewers, me); replaced after each action */
    glossary: any;
    onChange?: (glossary: any) => void;
}

export const GlossaryCertifyDialog: m.ClosureComponent<GlossaryCertifyDialog> = () => {
    let note = "",
        busy = false,
        reviewerId: number | undefined,
        role: "business" | "technical" = "business";
    return {
        view: ({ attrs }) => {
            const glossary = attrs.glossary ?? {},
                g: Gov = glossary.governance ?? {},
                me = String(glossary.me ?? ($V.user.me as any)?.id ?? ""),
                state = glossaryState(g),
                request = g.request,
                roleName = (r?: string) => (r == "technical" ? $L.l1403 : $L.l1402).toLowerCase(),
                isReviewer = !!request && String(request.reviewerId) == me,
                selfRequest = !!request && String(request.byId) == me,
                canRequest = (state == "draft" || state == "stale") && !request,
                reviewers: Array<{ id: number; name: string; email?: string }> = glossary.reviewers ?? [],
                run = (action: Action) => {
                    if (busy) return;
                    busy = true;
                    certifyGlossary(attrs.product.id, {
                        action,
                        note: note.trim() || undefined,
                        reviewerId: action == "request" ? reviewerId : undefined,
                        reviewerRole: action == "request" ? role : undefined,
                    })
                        .then((r: any) => {
                            const data = r?.data ?? r;
                            attrs.glossary = data;
                            attrs.onChange?.(data);
                            note = "";
                            $U.toast.open({
                                type: "success",
                                message: { request: $L.l1323, cancel: $L.l1324, certify: $L.l1425, reject: $L.l1325, withdraw: $L.l1277 }[
                                    action
                                ],
                            });
                            (action == "certify" || action == "request") && $U.dialog.close(attrs);
                        })
                        .catch(() => undefined)
                        .finally(() => ((busy = false), m.redraw()));
                },
                steps: Array<[string, boolean]> = [
                    [$L.l1326, !!request || state == "certified" || state == "stale"],
                    [$L.l1381, !!request || state == "certified"],
                    [$L.l1280, state == "certified" || state == "stale"],
                ];
            return (
                <div class="BICertifyDialog">
                    <header data-cert-head>
                        <span data-cert-icon>
                            <i class="vp:i-[tabler--book-2]" />
                        </span>
                        <div>
                            <b>{$L.l1426}</b>
                            <small>
                                {attrs.product.name} · v{g.version || 1}
                            </small>
                        </div>
                        {m(DialogControls, { dialog: attrs, join: true })}
                    </header>

                    <div data-cert-body>
                        <ol data-cert-steps>
                            {steps.map(([label, done]) => (
                                <li data-done={done ? "true" : "false"}>
                                    <i />
                                    {label}
                                </li>
                            ))}
                        </ol>
                        <p data-cert-info>
                            <i class="vp:i-[tabler--info-circle]" />
                            {$L.l1427}
                        </p>
                        {(state == "certified" || state == "stale") && (
                            <p data-cert-who data-stale={state == "stale" ? "true" : undefined}>
                                {(state == "stale" ? $L.l1428 : $L.l1429)
                                    .replace("%v%", String(g.certified.version))
                                    .replace("%by%", g.certified.by || "—")
                                    .replace("%role%", roleName(g.certified.reviewerRole))}{" "}
                                · {$U.date.humanized(g.certified.at)}
                                {g.certified.note && <em>“{g.certified.note}”</em>}
                            </p>
                        )}
                        {request && (
                            <p data-cert-who data-request>
                                {$L.l1338.replace("%by%", request.by || "—")} · {$U.date.humanized(request.at)}
                                <b data-assignee>
                                    <i class="vp:i-[tabler--user-check]" />
                                    {$L.l1405.replace("%r%", request.reviewer || "—").replace("%role%", roleName(request.reviewerRole))}
                                </b>
                                {request.note && <em>“{request.note}”</em>}
                            </p>
                        )}

                        {/** The assigned reviewer signs off (or not), saying what they checked */}
                        {isReviewer && (
                            <section data-cert-section>
                                <h5>{$L.l1383}</h5>
                                <small data-cert-hint>
                                    {request.reviewerRole == "technical" ? $L.l1430 : $L.l1431}
                                </small>
                                <textarea
                                    class="vp:textarea vp:textarea-sm vp:w-full"
                                    rows={2}
                                    maxlength={500}
                                    placeholder={$L.l1341}
                                    value={note}
                                    oninput={(e: Event) => (note = (e.target as HTMLTextAreaElement).value)}
                                />
                            </section>
                        )}

                        {/** Ask a named reviewer, business or technical */}
                        {canRequest && (
                            <section data-cert-section data-cert-ask>
                                <h5>{$L.l1399}</h5>
                                {reviewers.length ? (
                                    [
                                        <div data-cert-field>
                                            <span>{$L.l1400}</span>
                                            <select
                                                class="vp:select vp:select-sm"
                                                onchange={(e: Event) =>
                                                    (reviewerId = Number((e.target as HTMLSelectElement).value) || undefined)
                                                }
                                            >
                                                <option value="" selected={!reviewerId}>
                                                    {$L.l1401}
                                                </option>
                                                {reviewers.map((r) => (
                                                    <option value={r.id} selected={reviewerId == r.id}>
                                                        {r.name}
                                                        {r.email ? ` · ${r.email}` : ""}
                                                    </option>
                                                ))}
                                            </select>
                                        </div>,
                                        <div data-cert-field>
                                            <span>{$L.l1410}</span>
                                            <div class="vp:join" data-cert-role>
                                                {(["business", "technical"] as const).map((r) => (
                                                    <button
                                                        type="button"
                                                        class="vp:join-item vp:btn vp:btn-sm"
                                                        aria-pressed={role == r ? "true" : "false"}
                                                        onclick={() => (role = r)}
                                                    >
                                                        <i class={r == "business" ? "vp:i-[tabler--briefcase]" : "vp:i-[tabler--code]"} />
                                                        {r == "business" ? $L.l1402 : $L.l1403}
                                                    </button>
                                                ))}
                                            </div>
                                        </div>,
                                        <small data-cert-hint>{role == "business" ? $L.l1431 : $L.l1430}</small>,
                                        <textarea
                                            class="vp:textarea vp:textarea-sm vp:w-full"
                                            rows={2}
                                            maxlength={500}
                                            placeholder={$L.l1342}
                                            value={note}
                                            oninput={(e: Event) => (note = (e.target as HTMLTextAreaElement).value)}
                                        />,
                                    ]
                                ) : (
                                    <p data-cert-info data-blocked="true">
                                        <i class="vp:i-[tabler--user-plus]" />
                                        <span>
                                            {$L.l1407}{" "}
                                            {m(
                                                m.route.Link,
                                                { href: $V.routes.list.users, onclick: () => $U.dialog.close(attrs) },
                                                $L.l1408,
                                            )}
                                        </span>
                                    </p>
                                )}
                            </section>
                        )}

                        {!!g.history?.length && (
                            <details data-cert-history>
                                <summary>
                                    {$L.l1343} <small>{g.history.length}</small>
                                </summary>
                                <ol>
                                    {g.history.map((e) => (
                                        <li data-action={e.action}>
                                            <i class={EVENT[e.action]?.[0] ?? "vp:i-[tabler--point]"} />
                                            <span>
                                                <b>{EVENT[e.action]?.[1] ?? e.action}</b> · v{e.version}
                                                {e.by && ` · ${e.by}`}
                                                {e.note && <em>“{e.note}”</em>}
                                            </span>
                                            <time>{$U.date.humanized(e.at)}</time>
                                        </li>
                                    ))}
                                </ol>
                            </details>
                        )}
                    </div>

                    <footer data-cert-actions>
                        {request && !isReviewer && (
                            <p data-cert-info>
                                <i class="vp:i-[tabler--hourglass]" />
                                {$L.l1406.replace("%r%", request.reviewer || "—").replace("%role%", roleName(request.reviewerRole))}
                            </p>
                        )}
                        {(state == "certified" || state == "stale") &&
                            (String(attrs.product.owner?.id ?? "") == me || String(g.certified?.byId) == me) && (
                                <button type="button" data-link data-danger disabled={busy} onclick={() => run("withdraw")}>
                                    {$L.l1278}
                                </button>
                            )}
                        <span />
                        {request && selfRequest && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={busy} onclick={() => run("cancel")}>
                                {$L.l1386}
                            </button>
                        )}
                        {isReviewer && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={busy} onclick={() => run("reject")}>
                                {$L.l1332}
                            </button>
                        )}
                        {isReviewer && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy} onclick={() => run("certify")}>
                                <i class="vp:i-[tabler--rosette-discount-check]" />
                                {$L.l1432.replace("%v%", String(g.version || 1))}
                            </button>
                        )}
                        {canRequest && !!reviewers.length && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm vp:btn-primary"
                                disabled={busy || !reviewerId}
                                onclick={() => run("request")}
                            >
                                <i class="vp:i-[tabler--send]" />
                                {$L.l1333}
                            </button>
                        )}
                    </footer>
                </div>
            );
        },
    };
};
