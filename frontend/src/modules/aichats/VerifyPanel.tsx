import m from "mithril";

import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";

/** Text of the verified-answers screens (kept together so it can move into the locale files in one step). */
export const VT = {
    title: "Verify answer",
    intro: "Approve this answer once: whenever someone asks this question, PulseIQ runs the SQL below fresh, with their own access, and shows a Verified badge with your name.",
    question: "Question",
    phrasings: "Other ways to ask it (one per line)",
    sql: "SQL (read-only)",
    preview: "Preview",
    previewing: "Running…",
    save: "Save verified answer",
    saved: "Saved as a verified answer.",
    rows: "rows",
    firstRows: "First rows",
    atLeast: "at least",
    capped: "(capped)",
    verify: "Verify",
    verifiedTab: "Verified answers",
    listIntro: "Questions approved by the data team. Anyone who asks them gets the approved SQL, run fresh with their own access.",
    empty: "No verified answers yet. Choose Verify under an answer.",
    statusVerified: "Verified",
    statusReview: "Needs review",
    by: "approved by",
    used: "used",
    edit: "Edit",
    recheck: "Re-check",
    remove: "Remove verified answer",
};

interface VerifyPanel extends VPTypeApp.DialogAttributes {
    productId: number | string;
    question: string;
    sql?: string;
    phrasings?: Array<string>;
    /** answer | feedback | benchmark */
    source?: string;
    /** editing an existing entry */
    entryKey?: string;
    onsaved?: () => void;
}

type Run = { ok: boolean; error?: string; columns: Array<string>; rows: Array<Array<any>>; rowCount: number; rowCountCapped?: boolean };

/** Storage limits (the server refuses longer text with 400 and never cuts it). */
const LIMITS = { question: 1000, sql: 20000 };

/** The Verify answer panel: edit the question, other phrasings and the SQL, preview the result, then save. */
export const VerifyPanel: m.ClosureComponent<VerifyPanel> = ({ attrs }) => {
    let question = attrs.question,
        phrasings = (attrs.phrasings ?? []).join("\n"),
        sql = attrs.sql ?? "",
        run: Run | undefined,
        busy = false,
        error = "";
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        message = (e: any) => e?.response?.message ?? e?.message ?? "Something went wrong.",
        preview = () => {
            busy = true;
            error = "";
            run = undefined;
            return $U.http
                .query({ method: "POST", url: $V.api.endpoints.pulseiq.verifiedPreview, background: true, body: { productId: attrs.productId, sql } } as any)
                .then((r: any) => {
                    run = (r?.data ?? r) as Run;
                    if (!run.ok) error = run.error ?? "The SQL could not be run.";
                })
                .catch((e: any) => (error = message(e)))
                .finally(() => ((busy = false), m.redraw()));
        },
        save = () => {
            busy = true;
            error = "";
            const body = { productId: attrs.productId, question, sql, source: attrs.source, phrasings: phrasings.split("\n").map((p) => p.trim()).filter(Boolean) };
            return $U.http
                .query({
                    method: attrs.entryKey ? "PUT" : "POST",
                    url: attrs.entryKey ? $V.api.endpoints.pulseiq.verifiedItem : $V.api.endpoints.pulseiq.verified,
                    params: attrs.entryKey ? { key: attrs.entryKey } : undefined,
                    background: true,
                    body,
                } as any)
                .then(() => {
                    $U.toast.open({ type: "success", message: VT.saved });
                    attrs.onsaved?.();
                    $U.dialog.close(attrs);
                })
                .catch((e: any) => (error = message(e)))
                .finally(() => ((busy = false), m.redraw()));
        };
    dialog._screen.size = "large";
    return {
        view: () => (
            <article class="PulseIqTeam" data-verify-panel>
                <header>
                    <div>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">{VT.title}</h3>
                        <p class="vp:text-xs vp:opacity-80">{VT.intro}</p>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <section>
                    <form
                        onsubmit={(e: Event) => {
                            e.preventDefault();
                            save();
                        }}
                    >
                        <label class="vp:block vp:text-sm">
                            {VT.question}
                            <input class="vp:input vp:w-full" maxlength={LIMITS.question} value={question} oninput={(e: any) => ((question = e.target.value), (run = undefined))} />
                        </label>
                        <label class="vp:block vp:text-sm vp:mt-2">
                            {VT.phrasings}
                            <textarea class="vp:textarea vp:w-full" rows={3} value={phrasings} oninput={(e: any) => (phrasings = e.target.value)} />
                        </label>
                        <label class="vp:block vp:text-sm vp:mt-2">
                            {VT.sql}
                            <textarea
                                class="vp:textarea vp:w-full vp:font-mono"
                                rows={8}
                                maxlength={LIMITS.sql}
                                value={sql}
                                oninput={(e: any) => ((sql = e.target.value), (run = undefined))}
                            />
                        </label>
                        <div class="vp:flex vp:gap-2 vp:mt-3">
                            <button type="button" class="vp:btn vp:btn-sm" disabled={busy || !sql.trim()} onclick={preview}>
                                {busy ? VT.previewing : VT.preview}
                            </button>
                            <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy || !sql.trim() || !question.trim() || run?.ok === false}>
                                {VT.save}
                            </button>
                        </div>
                        {error && (
                            <p role="alert" data-verify-error class="vp:text-error vp:text-sm vp:mt-2">
                                {error}
                            </p>
                        )}
                        {run?.ok && (
                            <div data-verify-preview class="vp:mt-3 vp:overflow-auto">
                                <p class="vp:text-sm">
                                    {VT.firstRows}: {run.rows.length} / {run.rowCountCapped ? `${VT.atLeast} ${run.rowCount} ${VT.rows} ${VT.capped}` : `${run.rowCount} ${VT.rows}`}
                                </p>
                                <table class="vp:table vp:table-xs">
                                    <thead>
                                        <tr>{run.columns.map((c) => <th>{c}</th>)}</tr>
                                    </thead>
                                    <tbody>
                                        {run.rows.map((r) => (
                                            <tr>{r.map((v) => <td>{String(v ?? "")}</td>)}</tr>
                                        ))}
                                    </tbody>
                                </table>
                            </div>
                        )}
                    </form>
                </section>
            </article>
        ),
    };
};
