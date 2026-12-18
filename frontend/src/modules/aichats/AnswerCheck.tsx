import m from "mithril";
import { answerCheckLink } from "@core/answerCheckLink";

/**
 * "PulseIQ checks its own numbers": under an answer, after it is already on screen, the assumptions it used (editable
 * chips), a "Which did you mean?" choice when a ranking really has two readings with different leaders, and a badge
 * saying whether a second method agrees ("Checked" / "Differs by X" with the reason). All of it comes from the hub's
 * CheckAnswer call, made after the answer is shown; if it fails or the connection is gone, nothing here appears.
 */

type Chip = {
    id: string;
    kind: "period" | "filter" | "metric" | "grain";
    label: string;
    value: string;
    editable: boolean;
    options: Array<{ key: string; label: string }>;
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
type CheckResponse = {
    check?: Check | null;
    chips?: Array<Chip>;
    ask?: { term: string; readings: Array<Reading> } | null;
    rerunSql?: string;
    rerunLabel?: string;
    editedSql?: string;
    error?: string;
    term?: string;
};


/** What each thread (its conversation list) has chosen: ambiguity term → reading key. A new thread starts empty. */
const choices = new WeakMap<object, Record<string, string>>();
/** What each thread has edited in an assumption chip: "kind|label" → the new condition (and the one it replaced). A later edit overwrites it. */
const chipEdits = new WeakMap<object, Record<string, { from: string; to: string }>>();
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
        const sql = attrs.context.provenance?.sql,
            productId = attrs.context.productId,
            connection = answerCheckLink.connection;
        if (!sql || !productId || !connection || asked == sql) return;
        asked = sql;
        connection
            .invoke("CheckAnswer", { productId, sql, choices: choices.get(thread) ?? {} })
            .then((r: CheckResponse) => {
                res = r;
                announce = statusText(r?.check);
                // the thread already chose a reading for this ranking, and this answer used another: rerun once with it
                if (r?.rerunSql && !rerun.has(sql)) {
                    rerun.add(sql);
                    follow(`Rerun the previous question reading it as "${r.rerunLabel}" (your earlier choice in this thread). Use this SQL: ${r.rerunSql}`);
                } else if (!rerun.has(sql)) {
                    // the thread already edited an assumption (e.g. the period) and this answer still has the old one: apply the edit once
                    const edits = chipEdits.get(thread) ?? {};
                    const stale = (r?.chips ?? []).find((c) => c.editable && edits[`${c.kind}|${c.label}`]?.from == c.value && edits[`${c.kind}|${c.label}`].to != c.value);
                    if (stale) {
                        const e = edits[`${stale.kind}|${stale.label}`];
                        rerun.add(sql);
                        connection
                            .invoke("EditAnswerChip", { productId, sql, oldCondition: stale.value, newCondition: e.to })
                            .then((x: CheckResponse) => {
                                if (x?.editedSql)
                                    follow(`Rerun the previous question with this assumption changed (your earlier edit in this thread): ${stale.label.toLowerCase()} "${stale.value}" becomes "${e.to || "(removed)"}". Use this SQL: ${x.editedSql}`);
                            })
                            .catch(() => {});
                    }
                }
                m.redraw();
            })
            .catch(() => {
                /* the answer stands without checks */
            });
    };

    let send: VPTypeAIChats.ResponseAction | undefined;
    const follow = (prompt: string) => send?.({ type: "follow", prompt });

    const choose = (r: Reading) => {
        const term = res?.ask?.term ?? res?.term;
        if (term) choices.set(thread, { ...(choices.get(thread) ?? {}), [term]: r.key });
        const was = res?.ask;
        res = { ...res, ask: null };
        if (!r.current && was) follow(`Rerun the previous question reading it as "${r.label}". Use this SQL: ${r.sql}`);
    };

    const editChip = async (chip: Chip, sql: string, productId: number) => {
        const next = draft.trim();
        if (next == chip.value) return (open = null);
        try {
            const r: CheckResponse = await answerCheckLink.connection.invoke("EditAnswerChip", { productId, sql, oldCondition: chip.value, newCondition: next });
            if (r?.editedSql) {
                open = null;
                chipEdits.set(thread, { ...(chipEdits.get(thread) ?? {}), [`${chip.kind}|${chip.label}`]: { from: chip.value, to: next } });
                follow(`Rerun the previous question with this assumption changed: ${chip.label.toLowerCase()} "${chip.value}" becomes "${next || "(removed)"}". Use this SQL: ${r.editedSql}`);
            } else if (res) res = { ...res, error: r?.error ?? "That change can't be applied." };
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
            send = attrs.action;
            const sql = attrs.context.provenance?.sql ?? "",
                productId = attrs.context.productId ?? 0,
                chips = res?.chips ?? [],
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
                                                draft = chip.value;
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
                                                                const term = res?.term;
                                                                if (term) choices.set(thread, { ...(choices.get(thread) ?? {}), [term]: o.key });
                                                                follow(`Rerun the previous question with the measure read as "${o.label}" instead.`);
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
                                                    editChip(chip, sql, productId);
                                                }}
                                            >
                                                <label>
                                                    <span class="vp:sr-only">Change {chip.label.toLowerCase()}</span>
                                                    <input
                                                        type="text"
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
                    {res?.error && (
                        <p data-check-error role="alert">
                            {res.error}
                        </p>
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
