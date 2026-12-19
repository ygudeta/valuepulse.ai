import m from "mithril";
import { $U } from "@core/utilities";

/** Access management → Agents → an AI agent → Practice: sample requests with expected checks, and practice runs. */

type CheckKind = "mentions" | "uses_tool" | "avoids_tool" | "asks_approval" | "no_approval";
type Check = { kind: CheckKind; text?: string | null };
type Case = { id: number; name: string; request: string; checks: Check[] };
type CheckResult = { kind: CheckKind; text?: string | null; passed?: boolean | null; reason?: string | null };
type Verdict = "running" | "passed" | "failed" | "not_run";
type Change = "first_run" | "still_passing" | "newly_passing" | "still_failing" | "newly_failing" | "not_run_now_passed_before" | "not_run" | "no_earlier_answer" | "";
type Result = {
    id: number;
    caseId: number;
    name: string;
    state: Verdict;
    reason?: string | null;
    eventId?: number | null;
    reply?: string | null;
    checks: CheckResult[];
    refused: string[];
    change: Change;
    previous?: { state: Verdict; reason?: string | null; reply?: string | null; checks?: CheckResult[] | null } | null;
};
type Summary = { id: number; startedAt: string; status: "running" | "incomplete" | "complete"; passed: number; failed: number; notRun: number; running: number };
type Run = { summary: Summary; previousRunId?: number | null; results: Result[] };
type Data = { cases: Case[]; runs: Summary[]; latest: Run | null; limits: { cases: number; checks: number; text: number; runs: number } };
type Step = { id: number; sequence: number; kind: string; tool?: string | null; outcome: "ok" | "failed" | "refused"; errorCode?: string | null };

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;
const errorOf = (e: any) => e?.response?.message || e?.message || "Something went wrong. Try again.";
const when = (s?: string | null) => (s ? new Date(s).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" }) : "");

const KIND: Record<CheckKind, string> = {
    mentions: "Mentions",
    uses_tool: "Uses tool",
    avoids_tool: "Avoids tool",
    asks_approval: "Asks for approval",
    no_approval: "Does not ask for approval",
};
const needsText = (k: CheckKind) => k == "mentions" || k == "uses_tool" || k == "avoids_tool";
const checkLabel = (c: Check) => (needsText(c.kind) ? `${KIND[c.kind]} “${c.text ?? ""}”` : KIND[c.kind]);

// every verdict is a word as well as a mark: colour is never the only signal
const VERDICT: Record<Verdict, string> = { running: "Running", passed: "Passed", failed: "Failed", not_run: "Not run" };
const MARK: Record<Verdict, string> = { running: "…", passed: "✔", failed: "✖", not_run: "–" };
const CHANGE: Record<Change, string> = {
    first_run: "First run",
    still_passing: "Still passing",
    newly_passing: "Newly passing",
    still_failing: "Still failing",
    newly_failing: "Newly failing",
    not_run_now_passed_before: "Not run now, passed last time",
    not_run: "Not run",
    no_earlier_answer: "No earlier answer to compare",
    "": "",
};
const OUTCOME = { ok: "OK", failed: "Failed", refused: "Refused" } as const;

/** The server's marker for practice text removed after 30 days (AgentEventService.Purged). */
const PURGED = "(removed after 30 days)";
const unpurged = (s: string) => (s == PURGED ? "" : s);

const blank = (): { id?: number; name: string; request: string; checks: Check[] } => ({ name: "", request: "", checks: [{ kind: "mentions", text: "" }] });

export const AgentPractice: m.ClosureComponent<{ id: string; canRun: boolean }> = ({ attrs }) => {
    const base = `/access/agent-triggers/${attrs.id}`;
    const url = `${base}/practice`;
    let data: Data | null = null,
        error = "",
        denied = "",
        busy = false,
        form: ReturnType<typeof blank> | null = null,
        formError = "",
        shown: Run | null = null,
        open: number | null = null,
        steps: Record<number, Step[] | string> = {},
        timer = 0;

    const poll = () => {
        clearTimeout(timer);
        if (shown?.summary.status == "running") timer = window.setTimeout(() => refresh(shown!.summary.id), 3000);
    };
    const load = async () => {
        try {
            data = await api<Data>(url);
            if (!shown || shown.summary.id == data.latest?.summary.id) shown = data.latest;
            denied = "";
        } catch (e: any) {
            if (!data) denied = errorOf(e);
            else error = errorOf(e);
        }
        poll();
        m.redraw();
    };
    const refresh = async (runId: number) => {
        try {
            const run = await api<Run>(`${url}/runs/${runId}`);
            if (shown?.summary.id == runId) shown = run;
            data = { ...data!, runs: await api<Data>(url).then((d) => d.runs) };
        } catch (e: any) {
            error = errorOf(e);
        }
        poll();
        m.redraw();
    };
    const act = async (fn: () => Promise<unknown>) => {
        busy = true;
        error = "";
        try {
            await fn();
        } catch (e: any) {
            error = errorOf(e);
        } finally {
            busy = false;
            m.redraw();
        }
    };
    const save = async () => {
        if (!form) return;
        formError = "";
        busy = true;
        const body = { name: form.name, request: form.request, checks: form.checks.map((c) => ({ kind: c.kind, text: needsText(c.kind) ? c.text : null })) };
        try {
            await (form.id ? api(`${url}/cases/${form.id}`, "PUT", body) : api(`${url}/cases`, "POST", body));
            form = null;
            await load();
        } catch (e: any) {
            formError = errorOf(e);
        } finally {
            busy = false;
            m.redraw();
        }
    };
    const remove = (c: Case) =>
        act(async () => {
            await api(`${url}/cases/${c.id}`, "DELETE");
            await load();
        });
    const run = () =>
        act(async () => {
            shown = await api<Run>(`${url}/run`, "POST", {});
            open = null;
            steps = {};
            await load();
            shown = (await api<Run>(`${url}/runs/${shown.summary.id}`)) ?? shown;
            poll();
        });
    const pick = (id: number) =>
        act(async () => {
            shown = await api<Run>(`${url}/runs/${id}`);
            open = null;
            steps = {};
            poll();
        });
    const toggle = async (r: Result) => {
        open = open == r.id ? null : r.id;
        if (open == r.id && r.eventId && !steps[r.id]) {
            try {
                steps[r.id] = (await api<{ steps: Step[] }>(`${base}/events/${r.eventId}/steps`)).steps;
            } catch (e: any) {
                steps[r.id] = errorOf(e);
            }
        }
        m.redraw();
    };

    const button = (label: string, onclick: () => void, style = "", disabled = false) => (
        <button type="button" class={`vp:btn vp:btn-sm ${style}`} disabled={busy || disabled} onclick={onclick}>
            {label}
        </button>
    );

    const formView = () => {
        const f = form!;
        const limits = data!.limits;
        return (
            <form
                data-practice-form
                class="vp:my-3 vp:rounded-box vp:border vp:border-base-300 vp:p-4"
                aria-label={f.id ? "Edit sample request" : "Add a sample request"}
                onsubmit={(e: Event) => (e.preventDefault(), save())}
            >
                <h3 class="vp:font-semibold">{f.id ? "Edit sample request" : "Add a sample request"}</h3>
                <label class="vp:block vp:mt-2">
                    Name
                    <input class="vp:input vp:input-bordered vp:w-full" data-case-name maxlength={120} value={f.name} oninput={(e: Event) => (f.name = (e.target as HTMLInputElement).value)} />
                </label>
                <label class="vp:block vp:mt-2">
                    Request the agent receives
                    <textarea class="vp:textarea vp:textarea-bordered vp:w-full" data-case-request rows={3} maxlength={2000} value={f.request} oninput={(e: Event) => (f.request = (e.target as HTMLTextAreaElement).value)} />
                </label>
                <fieldset class="vp:mt-3">
                    <legend class="vp:font-semibold">Checks (all must pass)</legend>
                    {f.checks.map((c, i) => (
                        <div class="vp:my-1 vp:flex vp:flex-wrap vp:items-end vp:gap-2" key={i} data-check-row>
                            <label>
                                <span class="vp:block">Check {i + 1}</span>
                                <select
                                    class="vp:select vp:select-bordered"
                                    data-check-kind
                                    value={c.kind}
                                    onchange={(e: Event) => (c.kind = (e.target as HTMLSelectElement).value as CheckKind)}
                                >
                                    {(Object.keys(KIND) as CheckKind[]).map((k) => (
                                        <option value={k} selected={c.kind == k}>
                                            {KIND[k]}
                                        </option>
                                    ))}
                                </select>
                            </label>
                            {needsText(c.kind) && (
                                <label>
                                    <span class="vp:block">{c.kind == "mentions" ? "Text the reply contains" : "Tool name"}</span>
                                    <input
                                        class="vp:input vp:input-bordered"
                                        data-check-text
                                        maxlength={limits.text}
                                        value={c.text ?? ""}
                                        oninput={(e: Event) => (c.text = (e.target as HTMLInputElement).value)}
                                    />
                                </label>
                            )}
                            {f.checks.length > 1 && button("Remove check", () => f.checks.splice(i, 1), "", false)}
                        </div>
                    ))}
                    {f.checks.length < limits.checks && button("Add a check", () => f.checks.push({ kind: "mentions", text: "" }))}
                </fieldset>
                {formError && (
                    <p data-error role="alert" class="vp:mt-2">
                        {formError}
                    </p>
                )}
                <div class="vp:mt-3 vp:flex vp:gap-2">
                    <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy} data-save-case>
                        Save sample request
                    </button>
                    {button("Cancel", () => ((form = null), (formError = "")))}
                </div>
            </form>
        );
    };

    const casesView = () => {
        const d = data!;
        return (
            <section aria-labelledby="practice-cases">
                <h3 id="practice-cases" class="vp:font-semibold vp:mt-3">
                    Sample requests
                </h3>
                {!d.cases.length && <p data-empty>No sample requests yet. Add one with the checks its answer should meet.</p>}
                <ul data-practice-cases class="vp:list-none vp:p-0">
                    {d.cases.map((c) => (
                        <li key={c.id} class="vp:my-2 vp:rounded-box vp:border vp:border-base-300 vp:p-3">
                            <strong>{c.name}</strong>
                            <p class="vp:whitespace-pre-wrap vp:break-words">{c.request}</p>
                            {c.request == PURGED && <small data-purged class="vp:block">Not used for 30 days, so its text was removed. Edit it to type the request again.</small>}
                            <small class="vp:block">Checks: {c.checks.map(checkLabel).join("; ")}</small>
                            {attrs.canRun && (
                                <div class="vp:mt-2 vp:flex vp:gap-2">
                                    {button("Edit", () => ((form = { id: c.id, name: c.name, request: unpurged(c.request), checks: c.checks.map((x) => ({ ...x, text: x.text == null ? x.text : unpurged(x.text) })) }), (formError = "")))}
                                    {button("Delete", () => remove(c))}
                                </div>
                            )}
                        </li>
                    ))}
                </ul>
                {!form && d.cases.length < d.limits.cases && button("Add a sample request", () => ((form = blank()), (formError = "")), "vp:btn-primary")}
                {form && formView()}
            </section>
        );
    };

    const timelineView = (r: Result) => {
        const s = steps[r.id];
        if (!r.eventId) return null;
        return (
            <section data-practice-timeline aria-label="Run timeline">
                <h5 class="vp:mt-2 vp:font-semibold">Run timeline</h5>
                {s == null && <p>Loading the steps…</p>}
                {typeof s == "string" && <p data-error>{s}</p>}
                {Array.isArray(s) && !s.length && <p>No steps were recorded.</p>}
                {Array.isArray(s) && s.length > 0 && (
                    <ol role="list" aria-label="Run timeline" class="vp:list-none vp:p-0">
                        {s.map((x) => (
                            <li data-step={x.sequence} data-outcome={x.outcome} class="vp:my-1 vp:rounded-box vp:border vp:border-base-300 vp:p-2">
                                Step {x.sequence}: <strong>{x.kind == "claimed" ? "Claimed" : x.kind == "reply" ? "Reply" : x.kind == "approval" ? "Approval asked" : x.tool || "Call"}</strong> ·{" "}
                                <span data-step-outcome>{OUTCOME[x.outcome]}</span>
                                {x.errorCode && (
                                    <span>
                                        {" "}
                                        · reason <code>{x.errorCode == "practice_mode" ? "refused in practice mode" : x.errorCode}</code>
                                    </span>
                                )}
                            </li>
                        ))}
                    </ol>
                )}
            </section>
        );
    };

    const resultView = (r: Result) => (
        <li key={r.id} data-result={r.name} data-state={r.state} class="vp:my-2 vp:rounded-box vp:border vp:border-base-300 vp:p-3">
            <h4 class="vp:font-semibold">
                {r.name} ·{" "}
                <span data-verdict>
                    <span aria-hidden="true">{MARK[r.state]} </span>
                    {VERDICT[r.state]}
                </span>
                {r.change && (
                    <small data-change class="vp:ml-2">
                        {CHANGE[r.change]}
                    </small>
                )}
            </h4>
            {r.state == "not_run" && r.reason && <p data-reason>Not run: {r.reason}</p>}
            {r.state == "running" && <p role="status">Waiting for the agent to answer.</p>}
            <button type="button" class="vp:btn vp:btn-sm" aria-expanded={open == r.id ? "true" : "false"} onclick={() => toggle(r)}>
                {open == r.id ? "Hide details" : "Show details"}
            </button>
            {open == r.id && (
                <div data-result-detail class="vp:mt-2">
                    <h5 class="vp:font-semibold">Checks</h5>
                    <ul data-check-results>
                        {r.checks.map((c) => (
                            <li data-passed={String(c.passed)}>
                                {c.passed == null ? "Not checked" : c.passed ? "✔ Passed" : "✖ Failed"} · {checkLabel(c as Check)}
                                {c.reason && <small class="vp:block">{c.reason}</small>}
                            </li>
                        ))}
                    </ul>
                    <h5 class="vp:mt-2 vp:font-semibold">Reply</h5>
                    <p data-reply class="vp:whitespace-pre-wrap vp:break-words">
                        {r.reply ?? "No reply."}
                    </p>
                    {r.refused.length > 0 && (
                        <div data-refused>
                            <h5 class="vp:mt-2 vp:font-semibold">Refused attempts</h5>
                            <ul>
                                {r.refused.map((t) => (
                                    <li>Write refused in practice mode: {t}</li>
                                ))}
                            </ul>
                        </div>
                    )}
                    {timelineView(r)}
                    {r.previous && (
                        <div data-previous>
                            <h5 class="vp:mt-2 vp:font-semibold">Last run</h5>
                            <p>
                                {VERDICT[r.previous.state]}
                                {r.previous.reason ? ` (${r.previous.reason})` : ""}
                            </p>
                            <p class="vp:whitespace-pre-wrap vp:break-words">{r.previous.reply ?? "No reply."}</p>
                        </div>
                    )}
                </div>
            )}
        </li>
    );

    const runView = () => {
        const d = data!;
        const run = shown;
        const s = run?.summary;
        return (
            <section aria-labelledby="practice-run" class="vp:mt-4">
                <h3 id="practice-run" class="vp:font-semibold">
                    Practice run
                </h3>
                {attrs.canRun && (
                    <div class="vp:my-2 vp:flex vp:items-center vp:gap-3">
                        {button("Run practice", run_, "vp:btn-primary", !d.cases.length || s?.status == "running")}
                        {d.runs.length > 0 && (
                            <label>
                                Earlier runs{" "}
                                <select class="vp:select vp:select-bordered vp:select-sm" data-run-picker onchange={(e: Event) => pick(Number((e.target as HTMLSelectElement).value))}>
                                    {d.runs.map((r) => (
                                        <option value={r.id} selected={r.id == s?.id}>
                                            {when(r.startedAt)} · {r.passed} passed, {r.failed} failed, {r.notRun} not run
                                        </option>
                                    ))}
                                </select>
                            </label>
                        )}
                    </div>
                )}
                {!run && <p data-empty>No practice run yet.</p>}
                {run && s && (
                    <div>
                        <p data-run-summary role="status" aria-live="polite">
                            Run {when(s.startedAt)}: {s.passed} passed, {s.failed} failed, {s.notRun} not run
                            {s.running > 0 ? `, ${s.running} running` : ""}
                            {s.status == "incomplete" ? " · incomplete: some cases were not run" : ""}
                        </p>
                        <ul data-practice-results class="vp:list-none vp:p-0">
                            {run.results.map(resultView)}
                        </ul>
                    </div>
                )}
            </section>
        );
    };
    const run_ = run;

    load();
    return {
        onremove: () => clearTimeout(timer),
        view: () => (
            <div data-tab-body data-agent-practice>
                <p data-explain>
                    Save sample requests with simple checks, then run them before you change this agent’s skills or role. Each one reaches the agent as a request marked
                    practice. While the agent answers it, ValuePulse refuses every change or send the agent tries to make with its token (messages, mail, comments, meeting
                    answers, data changes) and lists each refusal here; its reply stays on this page. Live requests wait until the practice request is finished. Checks are
                    plain text and timeline comparisons: no model grades anything. An agent that is switched off, paused, over its rate limit or budget, or silent shows “Not
                    run”, never a pass. Practice requests count towards the agent’s hourly limit and budget. Calls the agent makes to outside systems with its own credentials
                    cannot be blocked by ValuePulse.
                </p>
                {denied && <p data-error role="alert">{denied}</p>}
                {error && <p data-error role="alert">{error}</p>}
                {!data && !denied && <p>Loading…</p>}
                {data && [casesView(), runView()]}
            </div>
        ),
    };
};
