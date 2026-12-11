import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { FloatingPopper } from "@elements/FloatingPopper";

/**
 * Certification that means something: what was checked, with evidence. The server runs the checks (certified data
 * products, defined measures, fresh data, no open warnings, production data, every widget with data); the certifier
 * confirms what no query can (totals reconcile, scope is right). Whoever asked does not sign off their own request,
 * and a failing check needs a written reason. An edit after sign-off keeps the badge but flags it as changed.
 */
type Action = "request" | "cancel" | "certify" | "reject" | "withdraw";

export type TrustCheck = { id: string; label: string; status: "pass" | "warn" | "fail"; detail?: string };
export type Trust = {
    checks: Array<TrustCheck>;
    attest: Array<{ id: string; label: string }>;
    sources: Array<string>;
    asOf?: string;
    certified?: any;
    certRequest?: any;
    certHistory?: Array<any>;
    canCertify?: boolean;
    selfRequest?: boolean;
    /** people in the company other than the requester: none = nobody can certify it */
    otherUsers?: number;
    /** the current user may withdraw a certification */
    canEdit?: boolean;
    /** who can be asked to certify (everyone in the company but you) */
    reviewers?: Array<{ id: number; name: string; email?: string }>;
};

interface BICertifyDialog extends VPTypeApp.DialogAttributes {
    entity: VPTypeBI.BoardLight;
    onChange?: () => void;
}

/** The state a board is in, for badges and menus. */
export const certState = (board: any): "certified" | "stale" | "requested" | "draft" =>
    board?.certified ? (board.certified.stale ? "stale" : "certified") : board?.certRequest ? "requested" : "draft";

export const canCertify = (board: any) => $U.auth.can($A.permissions.biBoardUpdate, $A.scopes.bi, board);

/** The board's trust checks, live from the server. */
export const loadTrust = (board: any): Promise<Trust | undefined> =>
    $U.http
        .query({ method: "GET", url: $V.api.endpoints.bi.trust, params: { id: board.id }, background: true } as any)
        .then((r: any) => (r?.data ?? r) as Trust)
        .catch(() => undefined);

export const certify = (
    board: any,
    action: Action,
    note?: string,
    attested?: Array<string>,
    reviewer?: { id: number; role: "business" | "technical" },
) =>
    $U.http
        .query({
            method: "POST",
            url: $V.api.endpoints.bi.certify,
            params: { id: board.id },
            body: { action, note: note?.trim() || undefined, attested, reviewerId: reviewer?.id, reviewerRole: reviewer?.role },
            error: (e: any) => e?.response?.error ?? e?.error ?? $L.l104,
        } as any)
        .then((response: any) => {
            const data = response?.data ?? response;
            board.certified = data?.certified ?? null;
            board.certRequest = data?.certRequest ?? null;
            board.certHistory = data?.certHistory ?? board.certHistory;
            $U.toast.open({
                type: "success",
                message: { request: $L.l1323, cancel: $L.l1324, certify: $L.l1276, reject: $L.l1325, withdraw: $L.l1277 }[
                    action
                ],
            });
            return true;
        })
        .catch(() => false);

const EVENT_LABEL = (action: string) =>
    ({
        requested: $L.l1326,
        cancelled: $L.l1327,
        certified: $L.l1280,
        rejected: $L.l1328,
        withdrawn: $L.l1329,
        edited: $L.l1330,
    })[action] ?? action;

const EVENT_ICON: Record<string, string> = {
    requested: "vp:i-[tabler--send]",
    cancelled: "vp:i-[tabler--x]",
    certified: "vp:i-[tabler--rosette-discount-check-filled]",
    rejected: "vp:i-[tabler--ban]",
    withdrawn: "vp:i-[tabler--rosette-discount-off]",
    edited: "vp:i-[tabler--pencil]",
};

const CHECK_ICON: Record<string, string> = {
    pass: "vp:i-[tabler--circle-check-filled]",
    warn: "vp:i-[tabler--alert-triangle-filled]",
    fail: "vp:i-[tabler--circle-x-filled]",
};

/** The checks as a list: status icon, what was checked, the evidence. */
export const TrustChecks: m.Component<{ checks?: Array<TrustCheck> }> = {
    view: ({ attrs: { checks } }) => {
        if (!checks)
            return (
                <p data-trust-loading>
                    <i class={$A.icons.ui.spinnerRing} />
                    {$L.l1379}
                </p>
            );
        // what needs attention first, failures before warnings; what passed folded into one line
        const rank = { fail: 0, warn: 1, pass: 2 } as Record<string, number>,
            attention = checks.filter((c) => c.status != "pass").sort((a, b) => rank[a.status] - rank[b.status]),
            passed = checks.filter((c) => c.status == "pass"),
            row = (c: TrustCheck) => (
                <li data-status={c.status}>
                    <i class={CHECK_ICON[c.status]} />
                    <div>
                        <b>{c.label}</b>
                        {c.detail && <small>{c.detail}</small>}
                    </div>
                </li>
            );
        return (
            <ul data-trust-checks>
                {attention.map(row)}
                {!!passed.length && (
                    <li data-passed>
                        <details>
                            <summary>
                                <i class={CHECK_ICON.pass} />
                                <b>{$L.l1397.replace("%n%", String(passed.length))}</b>
                                <small>{passed.map((c) => c.label).join(" · ")}</small>
                            </summary>
                            <ul>{passed.map(row)}</ul>
                        </details>
                    </li>
                )}
            </ul>
        );
    },
};

/** "5 of 6 checks pass" */
export const checksSummary = (checks?: Array<TrustCheck>) =>
    checks?.length
        ? $L.l1380
              .replace("%n%", String(checks.filter((c) => c.status == "pass").length))
              .replace("%t%", String(checks.length))
        : "";

export const BICertifyDialog: m.ClosureComponent<BICertifyDialog> = ({ attrs: first }) => {
    let note = "",
        busy = false,
        trust: Trust | undefined,
        reviewerId: number | undefined,
        role: "business" | "technical" = "business",
        attested = new Set<string>();
    const load = () => loadTrust(first.entity).then((t) => ((trust = t), m.redraw()));
    load();
    return {
        view: ({ attrs }) => {
            const board = attrs.entity as any,
                state = certState(board),
                request = board.certRequest,
                roleName = (r?: string) => (r == "technical" ? $L.l1403 : $L.l1402).toLowerCase(),
                // the reviewer the request names certifies or rejects it; editors may withdraw a certification
                isReviewer = !!trust?.canCertify,
                canEdit = trust?.canEdit ?? canCertify(board),
                selfRequest = trust?.selfRequest ?? String(request?.byId ?? "") == String(($V.user.me as any)?.id ?? ""),
                // after building: anyone asks a named reviewer (business or technical) to certify it
                canRequest = (state == "draft" || state == "stale") && !request,
                reviewers = trust?.reviewers ?? [],
                failing = (trust?.checks ?? []).filter((c) => c.status == "fail"),
                allAttested = (trust?.attest ?? []).every((a) => attested.has(a.id)),
                certifyReady = !!trust && allAttested && (!failing.length || !!note.trim()),
                run = (action: Action) => {
                    if (busy) return;
                    busy = true;
                    certify(
                        board,
                        action,
                        note,
                        action == "certify" ? [...attested] : undefined,
                        action == "request" && reviewerId ? { id: reviewerId, role } : undefined,
                    )
                        .then((ok) => {
                            if (!ok) return;
                            note = "";
                            attrs.onChange?.();
                            action == "certify" || action == "request" || action == "withdraw"
                                ? $U.dialog.close(attrs)
                                : load();
                        })
                        .finally(() => ((busy = false), m.redraw()));
                },
                steps: Array<[string, boolean]> = [
                    [$L.l1326, !!request || state == "certified" || state == "stale"],
                    [$L.l1381, !!request?.reviewerId || state == "certified"],
                    [$L.l1280, state == "certified" || state == "stale"],
                ],
                waitingFor = request?.reviewer
                    ? $L.l1406.replace("%r%", request.reviewer).replace("%role%", roleName(request.reviewerRole))
                    : $L.l1409;
            return (
                <div class="BICertifyDialog">
                    <header data-cert-head>
                        <span data-cert-icon>
                            <i class="vp:i-[tabler--rosette-discount-check]" />
                        </span>
                        <div>
                            <b>{$L.l1335}</b>
                            <small>{board.name}</small>
                        </div>
                        {m(DialogControls, { dialog: attrs, join: true })}
                    </header>

                    <div data-cert-body>
                        {/** Where it stands */}
                        <ol data-cert-steps data-state={state}>
                            {steps.map(([label, done]) => (
                                <li data-done={done ? "true" : "false"}>
                                    <i />
                                    {label}
                                </li>
                            ))}
                        </ol>
                        {(state == "certified" || state == "stale") && (
                            <p data-cert-who data-stale={state == "stale" ? "true" : undefined}>
                                {state == "stale"
                                    ? $L.l1337.replace("%by%", board.certified.by || "—")
                                    : `${$L.l1336.replace("%by%", board.certified.by || "—")}${
                                          board.certified.reviewerRole ? ` (${roleName(board.certified.reviewerRole)})` : ""
                                      } · ${$U.date.humanized(board.certified.at)}`}
                                {board.certified.note && <em>“{board.certified.note}”</em>}
                            </p>
                        )}
                        {request && (
                            <p data-cert-who data-request>
                                {$L.l1338.replace("%by%", request.by || "—")} · {$U.date.humanized(request.at)}
                                {request.reviewer && (
                                    <b data-assignee>
                                        <i class="vp:i-[tabler--user-check]" />
                                        {$L.l1405
                                            .replace("%r%", request.reviewer)
                                            .replace("%role%", roleName(request.reviewerRole))}
                                    </b>
                                )}
                                {request.note && <em>“{request.note}”</em>}
                            </p>
                        )}

                        {/** What was checked, with evidence */}
                        <section data-cert-section>
                            <h5>
                                {$L.l1382}
                                <small>{checksSummary(trust?.checks)}</small>
                            </h5>
                            {m(TrustChecks, { checks: trust?.checks })}
                        </section>

                        {/** The assigned reviewer: confirm the hand checks, say why if a check fails */}
                        {isReviewer && request && trust && (
                            <section data-cert-section>
                                <h5>{$L.l1383}</h5>
                                <ul data-cert-attest>
                                    {trust.attest.map((a) => (
                                        <li>
                                            <label>
                                                <input
                                                    type="checkbox"
                                                    class="vp:checkbox vp:checkbox-sm vp:checkbox-primary"
                                                    checked={attested.has(a.id)}
                                                    onchange={(e: Event) =>
                                                        (e.target as HTMLInputElement).checked
                                                            ? attested.add(a.id)
                                                            : attested.delete(a.id)
                                                    }
                                                />
                                                {a.label}
                                            </label>
                                        </li>
                                    ))}
                                </ul>
                                <textarea
                                    class="vp:textarea vp:textarea-sm vp:w-full"
                                    rows={2}
                                    maxlength={500}
                                    placeholder={failing.length ? $L.l1384 : $L.l1341}
                                    value={note}
                                    oninput={(e: Event) => (note = (e.target as HTMLTextAreaElement).value)}
                                />
                            </section>
                        )}

                        {/** Ask a named reviewer, business or technical */}
                        {canRequest && trust && (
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
                                                        <i
                                                            class={
                                                                r == "business"
                                                                    ? "vp:i-[tabler--briefcase]"
                                                                    : "vp:i-[tabler--code]"
                                                            }
                                                        />
                                                        {r == "business" ? $L.l1402 : $L.l1403}
                                                    </button>
                                                ))}
                                            </div>
                                        </div>,
                                        <small data-cert-hint>{role == "business" ? $L.l1411 : $L.l1412}</small>,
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
                                    // nobody else to ask yet: say so and where to invite someone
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

                        {/** History, folded */}
                        {!!board.certHistory?.length && (
                            <details data-cert-history>
                                <summary>
                                    {$L.l1343} <small>{board.certHistory.length}</small>
                                </summary>
                                <ol>
                                    {board.certHistory.map((e: any) => (
                                        <li data-action={e.action}>
                                            <i class={EVENT_ICON[e.action] ?? "vp:i-[tabler--point]"} />
                                            <span>
                                                <b>{EVENT_LABEL(e.action)}</b>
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

                    {/** Always ends in a clear next step: who it waits for on the left, the action on the right */}
                    <footer data-cert-actions>
                        {request && !isReviewer && (
                            <p data-cert-info data-blocked={request.reviewer ? undefined : "true"}>
                                <i class={request.reviewer ? "vp:i-[tabler--hourglass]" : "vp:i-[tabler--user-x]"} />
                                {waitingFor}
                            </p>
                        )}
                        {canEdit && (state == "certified" || state == "stale") && (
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
                        {isReviewer && request && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={busy} onclick={() => run("reject")}>
                                {$L.l1332}
                            </button>
                        )}
                        {isReviewer && request && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm vp:btn-primary"
                                disabled={busy || !certifyReady}
                                title={!certifyReady ? (failing.length && !note.trim() ? $L.l1384 : $L.l1387) : undefined}
                                onclick={() => run("certify")}
                            >
                                <i class="vp:i-[tabler--rosette-discount-check]" />
                                {state == "stale" ? $L.l1331 : $L.l1279}
                            </button>
                        )}
                        {canRequest && !!reviewers.length && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm vp:btn-primary"
                                disabled={busy || !reviewerId}
                                title={!reviewerId ? $L.l1401 : undefined}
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

export const openCertify = (entity: VPTypeBI.BoardLight, onChange?: () => void) =>
    $U.dialog.open(BICertifyDialog, { entity, onChange, _screen: { size: "small" } } as any);

/**
 * Trust badge for the board header: where the board stands at a glance ("Certified · 6/6 checks"), and on click the
 * checks with their evidence, who signed, the data's age and sources — so a reader knows whether to trust the numbers.
 */
export const BoardTrust: m.ClosureComponent<{ board: any; onChange?: () => void }> = () => {
    let trust: Trust | undefined,
        loading = false;
    const ensure = (board: any) => {
        if (trust || loading) return;
        loading = true;
        loadTrust(board).then((t) => ((trust = t), (loading = false), m.redraw()));
    };
    return {
        oninit: ({ attrs }) => ensure(attrs.board),
        view: ({ attrs: { board, onChange } }) => {
            const state = certState(board),
                checks = state == "certified" ? (board.certified?.checks ?? trust?.checks) : trust?.checks,
                failing = (checks ?? []).filter((c: TrustCheck) => c.status != "pass").length,
                label =
                    state == "certified"
                        ? $L.l1280
                        : state == "stale"
                          ? $L.l1345
                          : state == "requested"
                            ? $L.l1346
                            : $L.l1388,
                icon =
                    state == "certified"
                        ? "vp:i-[tabler--rosette-discount-check-filled]"
                        : state == "draft"
                          ? "vp:i-[tabler--shield-half]"
                          : state == "requested"
                            ? "vp:i-[tabler--send]"
                            : "vp:i-[tabler--rosette-discount]";
            return m(FloatingPopper, {
                options: { placement: "bottom-end", arrow: true },
                anchor: (
                    <button type="button" class="BoardTrust" data-state={state}>
                        <i class={icon} />
                        {label}
                        {checks && <small>{checksSummary(checks)}</small>}
                    </button>
                ),
                content: (
                    <div class="BoardTrustPanel">
                        <header>
                            <b>{label}</b>
                            {state == "certified" || state == "stale" ? (
                                <small>
                                    {$L.l1336.replace("%by%", board.certified?.by || "—")} ·{" "}
                                    {$U.date.humanized(board.certified?.at)}
                                </small>
                            ) : (
                                <small>{failing ? $L.l1389.replace("%n%", String(failing)) : $L.l1390}</small>
                            )}
                        </header>
                        {board.certified?.note && <p data-trust-note>“{board.certified.note}”</p>}
                        {m(TrustChecks, { checks })}
                        <dl>
                            <dt>{$L.l1391}</dt>
                            <dd>{trust?.asOf ? $U.date.humanized(trust.asOf) : "—"}</dd>
                            <dt>{$L.l1392}</dt>
                            <dd>{trust?.sources?.join(", ") || "—"}</dd>
                        </dl>
                        <button
                            type="button"
                            class="vp:btn vp:btn-sm vp:btn-block"
                            onclick={() => {
                                document.body.click();
                                openCertify(board, () => {
                                    trust = undefined;
                                    ensure(board);
                                    onChange?.();
                                });
                            }}
                        >
                            <i class="vp:i-[tabler--rosette-discount-check]" />
                            {$L.l1393}
                        </button>
                    </div>
                ),
            });
        },
    };
};
