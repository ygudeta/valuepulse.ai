import m from "mithril";
import { answerCheckLink } from "@core/answerCheckLink";

/**
 * "PulseIQ checks its own numbers": under an answer, after it is already on screen, the assumptions it used (editable
 * chips), a "Which did you mean?" choice when a ranking really has two readings with different leaders, and a badge
 * saying whether a second method agrees ("Checked" / "Differs by X" with the reason). All of it comes from the hub's
 * CheckAnswer call, made after the answer is shown; if it fails or the connection is gone, nothing here appears.
 * The browser names the answer by its checkId only: the SQL stays on the server, and a chip edit sends the chip's id,
 * a comparison and a value (the server builds the condition).
 */

type Chip = {
    id: string;
    kind: "period" | "filter" | "metric" | "grain";
    label: string;
    value: string;
    editable: boolean;
    options: Array<{ key: string; label: string }>;
    /** editable period/filter chips: the column (fixed), its comparison and value, and the comparisons allowed */
    column?: string;
    operator?: string;
    literal?: string;
    numeric?: boolean;
    operators?: Array<string>;
};
type Reading = { key: string; label: string; leader?: string; value?: string; sql: string; current: boolean };
type Check = {
    status: "checked" | "differs" | "skipped" | "unavailable" | "none";
    reason?: string;
    method?: string;
    answer?: number;
    second?: number;
    difference?: number;
    rows?: number;
    distinctRows?: number;
};
/** the answer a structured rerun gives: computed by the server from SQL it built, with an id of its own to check */
type Rerun = { answerId: string; label: string; columns: Array<string>; rows: Array<Array<string | null>>; truncated?: boolean };
type CheckResponse = {
    check?: Check | null;
    chips?: Array<Chip>;
    ask?: { term: string; readings: Array<Reading> } | null;
    rerunKey?: string;
    rerunLabel?: string;
    rerun?: Rerun;
    error?: string;
    term?: string;
};


/** What each thread (its conversation list) has chosen: ambiguity term → reading key. A new thread starts empty. */
const choices = new WeakMap<object, Record<string, string>>();
/** What each thread has edited in an assumption chip: "kind|column" → the condition it replaced and the new comparison and value. A later edit overwrites it. */
export type ChipEdit = { from: string; operator: string; value: string };
const chipEdits = new WeakMap<object, Record<string, ChipEdit>>();
/** SQL text compared as the same condition however its names are quoted or it is spaced (`s`.`height_cm` > 150 = s.height_cm > 150); text values keep their case */
export const sameSql = (sql?: string) => (sql ?? "").replace(/[`"\[\]]/g, "").replace(/\s+/g, " ").trim();
export const editKey = (c: Pick<Chip, "kind" | "column" | "label">) => `${c.kind}|${sameSql(c.column ?? c.label)}`;
/** the condition an edit makes, as the server writes it (only to tell whether an answer already has it) */
export const editedCondition = (c: Pick<Chip, "column" | "numeric">, e: ChipEdit) =>
    e.value ? `${c.column} ${e.operator} ${c.numeric ? e.value : `'${e.value.replace(/'/g, "''")}'`}` : "";
/** A8: the chip of a later answer in the thread that still has a condition the thread already edited (to apply the edit again) */
export const staleChip = <C extends Pick<Chip, "kind" | "column" | "label" | "value" | "editable" | "numeric">>(chips: Array<C>, edits: Record<string, ChipEdit>) =>
    chips.find((c) => {
        const e = c.editable && c.column ? edits[editKey(c)] : undefined;
        return !!e && sameSql(e.from) == sameSql(c.value) && sameSql(editedCondition(c, e)) != sameSql(c.value);
    });
/** answers already rerun for a remembered choice (never twice) */
const rerun = new Set<string>();

const fmt = (n?: number) =>
    n == null ? "–" : Math.abs(n - Math.round(n)) < 1e-9 ? Math.round(n).toLocaleString() : n.toLocaleString(undefined, { maximumFractionDigits: 2 });

const statusText = (c?: Check | null) =>
    !c || c.status == "none"
        ? ""
        : c.status == "checked"
          ? "Checked"
          : c.status == "differs"
            ? `Differs by ${fmt(Math.abs(c.difference ?? 0))}`
            : c.status == "skipped"
              ? "Check skipped (took too long)"
              : "Check could not run";

export const AnswerCheck: m.ClosureComponent<{
    context: VPTypeAIChats.AnswerContext;
    action?: VPTypeAIChats.ResponseAction;
}> = () => {
    let res: CheckResponse | null = null,
        asked = "",
        open: "badge" | string | null = null,
        draft = "",
        announce = "",
        thread: object = document.body;

    const run = (attrs: { context: VPTypeAIChats.AnswerContext }) => {
        const answerId = attrs.context.checkId,
            connection = answerCheckLink.connection;
        if (!answerId || !connection || asked == answerId) return;
        asked = answerId;
        connection
            .invoke("CheckAnswer", { answerId, choices: choices.get(thread) ?? {} })
            .then((r: CheckResponse) => {
                res = r;
                announce = statusText(r?.check);
                // the thread already chose a reading for this ranking, and this answer used another: rerun once with it
                if (r?.rerunKey && !rerun.has(answerId)) {
                    rerun.add(answerId);
                    rerunAnswer(answerId, { readingKey: r.rerunKey }).then(showError);
                } else if (!rerun.has(answerId)) {
                    // the thread already edited an assumption (e.g. the period) and this answer still has the old one: apply the edit once
                    const edits = chipEdits.get(thread) ?? {};
                    const stale = staleChip(r?.chips ?? [], edits);
                    if (stale) {
                        const e = edits[editKey(stale)];
                        rerun.add(answerId);
                        rerunAnswer(answerId, { chipId: stale.id, operator: e.operator, value: e.value }).then(showError);
                    }
                }
                m.redraw();
            })
            .catch(() => {
                /* the answer stands without checks */
            });
    };

    let shown: Rerun | null = null;
    let attrsId = "";
    /** a rerun is on its way (the reader sees that something happens, and can't send the same one twice) */
    let busy = false;
    /** a failed rerun is told to the reader (never dropped): the text the server gave, in the alert under the chips */
    const showError = (failed?: string) => {
        if (!failed) return;
        res = { ...(res ?? {}), error: failed };
        announce = failed;
        m.redraw();
    };
    /** the structured rerun: the server builds the SQL from the chip or reading named here, runs it and returns the rows */
    const rerunAnswer = async (answerId: string, what: { chipId?: string; operator?: string; value?: string; readingKey?: string }): Promise<string | undefined> => {
        busy = true;
        if (res?.error) res = { ...res, error: undefined };
        m.redraw();
        try {
            const r: CheckResponse = await answerCheckLink.connection!.invoke("RerunAnswer", { answerId, ...what });
            if (r?.rerun) {
                shown = r.rerun;
                announce = `Rerun: ${r.rerun.label}`;
                return undefined;
            }
            return r?.error ?? "That change can't be applied.";
        } catch {
            return "That change can't be applied.";
        } finally {
            busy = false;
            m.redraw();
        }
    };

    const choose = async (r: Reading) => {
        if (busy) return;
        const term = res?.ask?.term ?? res?.term;
        const before = choices.get(thread);
        if (term) choices.set(thread, { ...(before ?? {}), [term]: r.key });
        const was = res?.ask;
        res = { ...res, ask: null };
        if (r.current || !was || !attrsId) return;
        const failed = await rerunAnswer(attrsId, { readingKey: r.key });
        if (!failed) return;
        // the rerun did not happen: the thread has not chosen after all, and the card stays so the reader can try again
        if (term) choices.set(thread, before ?? {});
        res = { ...res, ask: was };
        showError(failed);
    };

    let draftOp = "";
    const editChip = async (chip: Chip, answerId: string) => {
        const value = draft.trim(),
            operator = draftOp || chip.operator || "=";
        if (value == (chip.literal ?? "") && operator == chip.operator) return (open = null);
        try {
            const failed = await rerunAnswer(answerId, { chipId: chip.id, operator, value });
            if (!failed) {
                open = null;
                chipEdits.set(thread, { ...(chipEdits.get(thread) ?? {}), [editKey(chip)]: { from: chip.value, operator, value } });
            } else if (res) res = { ...res, error: failed };
        } catch {
            if (res) res = { ...res, error: "That change can't be applied." };
        }
        m.redraw();
    };

    return {
        oncreate: ({ dom, attrs }) => {
            thread = (dom as HTMLElement).closest(".ConversationList") ?? document.body;
            run(attrs);
        },
        onupdate: ({ attrs }) => run(attrs),
        view: ({ attrs }) => {
            const answerId = attrs.context.checkId ?? "";
            attrsId = answerId;
            const chips = res?.chips ?? [],
                check = res?.check && res.check.status != "none" ? res.check : null,
                ask = res?.ask;
            return (
                <section data-answer-check aria-label="Assumptions and checks">
                    {/* a live region that exists from the start: the badge arrival is announced politely */}
                    <span class="vp:sr-only" role="status" aria-live="polite">
                        {announce}
                    </span>
                    {ask && (
                        <div data-ask role="group" aria-labelledby="vp-ask-title">
                            <b id="vp-ask-title">Which did you mean?</b>
                            <span>
                                The answer above assumes "{ask.readings.find((r) => r.current)?.label}". Pick one to rerun it:
                            </span>
                            <div data-readings>
                                {ask.readings.map((r) => (
                                    <button
                                        type="button"
                                        disabled={busy}
                                        data-reading={r.current ? "current" : "other"}
                                        aria-label={`${r.label}: ${r.leader?.trim() || "no name"}, ${r.value ?? ""}${r.current ? " (shown above)" : ""}`}
                                        onclick={() => choose(r)}
                                    >
                                        <span>{r.label}</span>
                                        <small>
                                            {r.leader?.trim() || "(no name)"} · {r.value}
                                        </small>
                                    </button>
                                ))}
                            </div>
                        </div>
                    )}
                    {!!chips.length && (
                        <ul data-chips aria-label="Assumptions">
                            {chips.map((chip) => {
                                const isOpen = open == chip.id,
                                    shown = chip.kind == "metric" ? (chip.options.find((o) => o.key == chip.value)?.label ?? chip.value) : chip.value;
                                return (
                                    <li data-chip-item>
                                        <button
                                            type="button"
                                            data-chip={chip.kind}
                                            aria-expanded={chip.editable ? String(isOpen) : undefined}
                                            aria-haspopup={chip.editable ? "true" : undefined}
                                            aria-label={`${chip.label}: ${shown}${chip.editable ? ". Press to change" : ""}`}
                                            onclick={() => {
                                                if (!chip.editable) return;
                                                open = isOpen ? null : chip.id;
                                                draft = chip.literal ?? "";
                                                draftOp = chip.operator ?? "";
                                                if (res) res = { ...res, error: undefined };
                                            }}
                                        >
                                            <small>{chip.label}</small> {shown}
                                        </button>
                                        {isOpen && chip.kind == "metric" && (
                                            <div data-chip-editor role="group" aria-label={`Change ${chip.label.toLowerCase()}`}>
                                                {chip.options
                                                    .filter((o) => o.key != chip.value)
                                                    .map((o) => (
                                                        <button
                                                            type="button"
                                                            onclick={() => {
                                                                open = null;
                                                                const term = res?.term,
                                                                    before = choices.get(thread);
                                                                if (term) choices.set(thread, { ...(before ?? {}), [term]: o.key });
                                                                rerunAnswer(answerId, { readingKey: o.key }).then((failed) => {
                                                                    // not applied: the thread has not chosen it
                                                                    if (failed && term) choices.set(thread, before ?? {});
                                                                    showError(failed);
                                                                });
                                                            }}
                                                        >
                                                            {o.label}
                                                        </button>
                                                    ))}
                                            </div>
                                        )}
                                        {isOpen && chip.kind != "metric" && (
                                            <form
                                                data-chip-editor
                                                onsubmit={(e: Event) => {
                                                    e.preventDefault();
                                                    editChip(chip, answerId);
                                                }}
                                            >
                                                <span data-chip-column>{chip.column}</span>
                                                <label>
                                                    <span class="vp:sr-only">Comparison for {chip.column}</span>
                                                    <select value={draftOp} onchange={(e: Event) => (draftOp = (e.target as HTMLSelectElement).value)}>
                                                        {(chip.operators ?? []).map((o) => (
                                                            <option value={o} selected={o == draftOp}>
                                                                {o}
                                                            </option>
                                                        ))}
                                                    </select>
                                                </label>
                                                <label>
                                                    <span class="vp:sr-only">
                                                        New value for {chip.column}
                                                        {chip.numeric ? " (a number; empty removes it)" : " (empty removes it)"}
                                                    </span>
                                                    <input
                                                        type="text"
                                                        inputmode={chip.numeric ? "decimal" : undefined}
                                                        value={draft}
                                                        oninput={(e: Event) => (draft = (e.target as HTMLInputElement).value)}
                                                        oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                                                    />
                                                </label>
                                                <button type="submit">Rerun</button>
                                                <button type="button" onclick={() => (open = null)}>
                                                    Cancel
                                                </button>
                                            </form>
                                        )}
                                    </li>
                                );
                            })}
                        </ul>
                    )}
                    {busy && (
                        <p data-rerunning aria-live="polite">
                            Rerunning…
                        </p>
                    )}
                    {res?.error && (
                        <p data-check-error role="alert">
                            {res.error}
                        </p>
                    )}
                    {shown && (
                        <div data-rerun role="region" aria-label={`Rerun: ${shown.label}`}>
                            <b>Rerun: {shown.label}</b>
                            <table>
                                <thead>
                                    <tr>{shown.columns.map((c) => <th scope="col">{c}</th>)}</tr>
                                </thead>
                                <tbody>
                                    {shown.rows.map((row) => (
                                        <tr>{row.map((v) => <td>{v ?? ""}</td>)}</tr>
                                    ))}
                                </tbody>
                            </table>
                            {shown.truncated && <small>Showing the first rows only.</small>}
                            {/* the rerun's own checks: a keyed vnode in a wrapper of its own (Mithril refuses keyed and unkeyed siblings in one list) */}
                            <div data-rerun-check>
                                {[m(AnswerCheck, { key: shown.answerId, context: { checkId: shown.answerId } as VPTypeAIChats.AnswerContext, action: attrs.action })]}
                            </div>
                        </div>
                    )}
                    {check && (
                        <div data-check-wrap>
                            <button
                                type="button"
                                data-check-badge={check.status}
                                aria-expanded={String(open == "badge")}
                                onclick={() => (open = open == "badge" ? null : "badge")}
                            >
                                {/* state is text and an icon shape, never colour alone */}
                                <span aria-hidden="true">{check.status == "checked" ? "✓" : check.status == "differs" ? "≠" : "–"}</span>{" "}
                                {statusText(check)}
                            </button>
                            {open == "badge" && (
                                <dl data-check-details>
                                    <dt>What was compared</dt>
                                    <dd>{check.method ?? "A second method"}</dd>
                                    {check.answer != null && (
                                        <>
                                            <dt>Numbers</dt>
                                            <dd>
                                                {fmt(check.answer)} (answer) and {fmt(check.second)} (second method)
                                            </dd>
                                        </>
                                    )}
                                    {check.rows != null && (
                                        <>
                                            <dt>Row counts</dt>
                                            <dd>
                                                {fmt(check.rows)} rows{check.distinctRows != null ? `, ${fmt(check.distinctRows)} distinct` : ""}
                                            </dd>
                                        </>
                                    )}
                                    {check.reason && (
                                        <>
                                            <dt>Why</dt>
                                            <dd>{check.reason}</dd>
                                        </>
                                    )}
                                </dl>
                            )}
                        </div>
                    )}
                </section>
            );
        },
    };
};
