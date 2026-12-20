import m from "mithril";
import { $U } from "@core/utilities";
import { copy } from "@modules/auth/MfaPage";
import { AgentPractice } from "./AgentPractice";

/** Access management → Agents → an AI agent: its queue, triggers and keys, pause and resume. */

type State = "pending" | "in_progress" | "done" | "failed" | "dismissed";
type AgentEvent = {
    id: number;
    source: string;
    state: State;
    requester: { id?: string; name: string };
    summary: string;
    link?: string | null;
    payload?: string | null;
    step: number;
    reply?: string | null;
    replyLink?: string | null;
    error?: string | null;
    createdAt: string;
};
type Trigger = "mention" | "email" | "invite" | "assignment" | "schedule" | "webhook";
type Agent = {
    id: string;
    name: string;
    clientId: string;
    canManage: boolean;
    agentAccount: boolean;
    isAgent: boolean;
    paused: boolean;
    ratePerHour: number;
    mailbox?: string | null;
    triggers: Record<Trigger, boolean>;
    cron?: string | null;
    timeZone?: string | null;
    nextRunAt?: string | null;
    webhookUrl?: string | null;
    hasSecret: boolean;
    counts: { pending: number; inProgress: number; done: number; failed: number };
    events: Array<{ e: AgentEvent; waiting?: string | null }>;
};
type Detail = {
    e: AgentEvent;
    chain: Array<{ id: number; step: number; from: string; to: string; summary?: string | null; state: State; error?: string | null }>;
    trail: Array<{ action: string; by: string; at: string; detail?: string }>;
};
type PanelTool = { name: string; description: string; module: string; access: "read" | "write"; usable: boolean; reason?: string | null; lastUsed?: string | null };
type ToolsPanel = { agent: string; role?: string | null; usable: number; tools: PanelTool[] };
type Step = {
    id: number;
    sequence: number;
    kind: "claimed" | "call" | "approval" | "reply";
    tool?: string | null;
    outcome: "ok" | "failed" | "refused";
    errorCode?: string | null;
    durationMs?: number | null;
    rows?: number | null;
    inputTokens?: number | null;
    outputTokens?: number | null;
    costUsd?: number | null;
    at: string;
    target?: { kind: string; id?: string | null; label?: string | null; link?: string | null } | null;
    approval?: { status: string; decidedBy?: string | null } | null;
};
type Steps = { keepDays: number; steps: Step[] };
type Secret = { id: string; label: string; hint: string; expiresAt: string; lastUsedAt?: string; state: string };

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;
const errorOf = (e: any) => e?.response?.message || e?.message || "Something went wrong. Try again.";
const when = (s?: string | null) => (s ? new Date(s).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" }) : "");
const value = (e: Event) => (e.target as HTMLInputElement).value;

const STATE: Record<State, string> = { pending: "Pending", in_progress: "In progress", done: "Done", failed: "Failed", dismissed: "Dismissed" };
const NOT_RECORDED = "Not recorded";
const OUTCOME = { ok: "OK", failed: "Failed", refused: "Refused" } as const;
const REASON: Record<string, string> = { not_allowed: "not allowed", failed: "failed", invalid_input: "invalid input", reply_refused: "reply refused" };
const APPROVAL: Record<string, string> = { pending: "waiting", approved: "approved", rejected: "rejected", expired: "expired", withdrawn: "withdrawn" };

const stepTitle = (s: Step) =>
    s.kind == "claimed" ? "Claimed" : s.kind == "reply" ? "Reply" : s.kind == "approval" ? "Approval asked" : s.tool || "Call";
const stepTarget = (s: Step) => (s.target ? s.target.label || `${s.target.kind.replace("_", " ")} ${s.target.id ?? ""}`.trim() : "");
const stepTokens = (s: Step) =>
    s.inputTokens == null && s.outputTokens == null ? NOT_RECORDED : `${s.inputTokens ?? 0} in, ${s.outputTokens ?? 0} out`;
const stepCost = (s: Step) => (s.costUsd == null ? NOT_RECORDED : `$${s.costUsd.toFixed(4)}`);
const stepApproval = (s: Step) =>
    s.approval ? `${APPROVAL[s.approval.status] ?? s.approval.status}${s.approval.decidedBy ? ` by ${s.approval.decidedBy}` : ""}` : "";
/** One sentence per step, for screen readers. */
const stepSentence = (s: Step) => {
    const parts = [`Step ${s.sequence}: ${stepTitle(s)}`];
    if (s.target) parts.push(`on ${stepTarget(s)}`);
    parts.push(OUTCOME[s.outcome]);
    if (s.errorCode) parts.push(`reason ${REASON[s.errorCode] ?? s.errorCode}`);
    if (s.durationMs != null) parts.push(`${s.durationMs} milliseconds`);
    if (s.rows != null) parts.push(`${s.rows} rows`);
    if (s.kind == "call") parts.push(`tokens ${stepTokens(s)}`, `cost ${stepCost(s)}`);
    if (s.approval) parts.push(stepApproval(s));
    return parts.join(", ") + ".";
};

const TRIGGERS: Array<[Trigger, string, string]> = [
    ["email", "Email", "Mail from people in the company to the agent's address."],
    ["mention", "Mention or direct message", "In channels it belongs to, or a direct message. @channel and @here never wake it."],
    ["invite", "Meeting invite", "A meeting with the agent among the guests."],
    ["assignment", "Assigned comment", "A document comment assigned to the agent, in a file it can open."],
    ["schedule", "Schedule", "A cron expression in a time zone, at most once a minute."],
    ["webhook", "Incoming webhook", "A signed call from another system, for example a failed build check."],
];

export const AgentPage: m.ClosureComponent<{ id: string }> = ({ attrs }) => {
    const base = `/access/agent-triggers/${attrs.id}`;
    let agent: Agent | null = null,
        denied = "",
        error = "",
        busy = false,
        tab: "queue" | "triggers" | "tools" | "practice" | "keys" = "queue",
        tools: ToolsPanel | null = null,
        toolsAsked = false,
        toolsError = "",
        filter: State | "" = "",
        detail: Detail | null = null,
        timeline: Steps | null = null,
        timelineError = "",
        failedOnly = false,
        stepFocus = 0,
        resume: Set<number> | null = null,
        secret = "",
        secrets: Array<Secret> | null = null,
        secretsError = "",
        schedule: { cron: string; timeZone: string; rate: string } | null = null,
        timer = 0;

    /** The run timeline of the open event; kept apart so a refusal here never hides the event itself. */
    const loadSteps = async (id: number) => {
        timeline = null;
        timelineError = "";
        failedOnly = false;
        stepFocus = 0;
        try {
            const t = await api<Steps>(`${base}/events/${id}/steps`);
            if (detail?.e.id == id) timeline = t;
        } catch (e: any) {
            if (detail?.e.id == id) timelineError = errorOf(e);
        }
    };
    const load = async () => {
        try {
            agent = await api<Agent>(base);
            schedule ??= {
                cron: agent.cron ?? "",
                timeZone: agent.timeZone ?? Intl.DateTimeFormat().resolvedOptions().timeZone,
                rate: String(agent.ratePerHour),
            };
            denied = "";
            // the open request is read again only when it moved, so its buttons match its state
            const row = detail && agent.events.find((x) => x.e.id == detail!.e.id);
            if (row && row.e.state != detail!.e.state) {
                detail = await api<Detail>(`${base}/events/${row.e.id}`);
                await loadSteps(row.e.id);
            }
        } catch (e: any) {
            if (!agent) denied = errorOf(e);
        }
        m.redraw();
    };
    const act = async (fn: () => Promise<unknown>) => {
        busy = true;
        error = "";
        try {
            await fn();
            await load();
        } catch (e: any) {
            error = errorOf(e);
        } finally {
            busy = false;
            m.redraw();
        }
    };
    const save = (change: Record<string, unknown>) => act(() => api(base, "PUT", change));
    const open = (id: number) =>
        act(async () => {
            detail = detail?.e.id == id ? null : await api<Detail>(`${base}/events/${id}`);
            if (detail) await loadSteps(id);
        });
    const change = (id: number, what: "retry" | "dismiss") =>
        act(async () => {
            await api(`${base}/events/${id}/${what}`, "POST", {});
            detail = null;
        });
    const keys = async () => {
        tab = "keys";
        secretsError = "";
        try {
            secrets = (await api<{ secrets: Array<Secret> }>(`/access/agents/${attrs.id}`)).secrets;
        } catch (e: any) {
            secretsError = errorOf(e);
        }
        m.redraw();
    };
    const pending = () => agent!.events.filter((x) => x.e.state == "pending");
    const openTools = async () => {
        tab = "tools";
        toolsError = "";
        try {
            tools = await api<ToolsPanel>(`/access/agents/${attrs.id}/tools`);
        } catch (e: any) {
            toolsError = errorOf(e);
        }
        m.redraw();
    };
    /** What this agent's role lets it use over MCP and REST, with the reason for each tool it cannot. */
    const toolsTab = () => (
        <div data-tab-body data-agent-tools>
            <p data-explain>
                Tools this agent can call on <code>/mcp</code> and <code>/api/agent-tools</code>. They use the same permission checks as the screens; a tool the role
                does not allow is listed with the reason. {m(m.route.Link, { href: "/developers/agent-tools" }, "API reference")}
            </p>
            {toolsError && <p data-error role="alert">{toolsError}</p>}
            {!toolsError && !tools && <p>Loading…</p>}
            {tools && (
                <p data-hint role="status">
                    {tools.usable} of {tools.tools.length} tools usable{tools.role ? ` with the role ${tools.role}` : ""}.
                </p>
            )}
            {tools && (
                <table data-am-table>
                    <caption class="vp:sr-only">Tools of {tools.agent}</caption>
                    <thead>
                        <tr>
                            <th scope="col">Tool</th>
                            <th scope="col">Module</th>
                            <th scope="col">Access</th>
                            <th scope="col">Status</th>
                            <th scope="col">Last used</th>
                        </tr>
                    </thead>
                    <tbody>
                        {tools.tools.map((t) => (
                            <tr data-tool={t.name} data-usable={t.usable ? "true" : "false"}>
                                <th scope="row">
                                    <code>{t.name}</code>
                                    <br />
                                    <small>{t.description.length > 110 ? t.description.slice(0, t.description.lastIndexOf(" ", 110)) + "…" : t.description}</small>
                                </th>
                                <td>{t.module}</td>
                                <td>
                                    <span class={`vp:badge vp:badge-sm ${t.access == "write" ? "vp:badge-warning" : "vp:badge-ghost"}`}>{t.access == "write" ? "Write" : "Read"}</span>
                                </td>
                                <td>{t.usable ? "Usable" : `Not available: ${t.reason}`}</td>
                                <td>{t.lastUsed ? when(t.lastUsed) : "Never"}</td>
                            </tr>
                        ))}
                    </tbody>
                </table>
            )}
        </div>
    );

    const button = (label: string, onclick: () => void, style = "", disabled = false) => (
        <button type="button" class={`vp:btn vp:btn-sm ${style}`} disabled={busy || disabled} onclick={onclick}>
            {label}
        </button>
    );

    // a real address, so the keyboard reaches it and it opens in a new tab like any link
    const link = (to: string, label: string) => (
        <a class="vp:link vp:mr-4" href={to} onclick={(e: Event) => (e.preventDefault(), m.route.set(to))}>
            {label}
        </a>
    );

    const stepKeys = (e: KeyboardEvent, count: number) => {
        const next = e.key == "ArrowDown" ? stepFocus + 1 : e.key == "ArrowUp" ? stepFocus - 1 : e.key == "Home" ? 0 : e.key == "End" ? count - 1 : null;
        if (next == null || count == 0) return;
        e.preventDefault();
        stepFocus = Math.max(0, Math.min(count - 1, next));
        m.redraw.sync();
        ((e.currentTarget as HTMLElement).children[stepFocus] as HTMLElement | undefined)?.focus();
    };

    const timelineView = () => {
        if (timelineError)
            return (
                <section data-agent-timeline class="vp:mt-3">
                    <h5 class="vp:font-semibold">Timeline</h5>
                    <p data-timeline-error>{timelineError}</p>
                </section>
            );
        if (!timeline)
            return (
                <section data-agent-timeline class="vp:mt-3">
                    <h5 class="vp:font-semibold">Timeline</h5>
                    <p>Loading the steps…</p>
                </section>
            );
        const all = Array.isArray(timeline.steps) ? timeline.steps : [];
        const shown = failedOnly ? all.filter((s) => s.outcome != "ok") : all;
        if (stepFocus >= shown.length) stepFocus = 0;
        return (
            <section data-agent-timeline class="vp:mt-3" aria-labelledby="agent-timeline-title">
                <h5 id="agent-timeline-title" class="vp:font-semibold">
                    Timeline
                </h5>
                <p>
                    <small>Steps are kept for {timeline.keepDays ?? 30} days.</small>
                </p>
                {all.length > 0 && (
                    <label class="vp:flex vp:items-center vp:gap-2">
                        <input
                            type="checkbox"
                            data-failed-only
                            checked={failedOnly}
                            onchange={(e: Event) => {
                                failedOnly = (e.target as HTMLInputElement).checked;
                                stepFocus = 0;
                            }}
                        />
                        Failed steps only
                    </label>
                )}
                <p data-timeline-count role="status" aria-live="polite">
                    {all.length == 0 ? "No steps were recorded for this request." : `${shown.length} of ${all.length} steps shown`}
                </p>
                {shown.length > 0 && (
                    <ol data-timeline-list role="list" aria-label="Run timeline" class="vp:list-none vp:p-0" onkeydown={(e: KeyboardEvent) => stepKeys(e, shown.length)}>
                        {shown.map((s, i) => (
                            <li
                                key={s.id}
                                data-step={s.sequence}
                                data-outcome={s.outcome}
                                tabindex={i == stepFocus ? "0" : "-1"}
                                aria-label={stepSentence(s)}
                                onfocus={() => (stepFocus = i)}
                                class="vp:my-1 vp:rounded-box vp:border vp:border-base-300 vp:p-2"
                            >
                                <strong>{stepTitle(s)}</strong> · <span data-step-outcome>{OUTCOME[s.outcome]}</span>
                                {s.errorCode && (
                                    <span>
                                        {" "}
                                        · reason <code data-step-reason>{s.errorCode}</code>
                                    </span>
                                )}
                                <small class="vp:block">
                                    {when(s.at)}
                                    {s.target && ` · ${stepTarget(s)}`}
                                    {s.durationMs != null && ` · ${s.durationMs} ms`}
                                    {s.rows != null && ` · ${s.rows} rows`}
                                </small>
                                {s.kind == "call" && (
                                    <small class="vp:block">
                                        Tokens: <span data-step-tokens>{stepTokens(s)}</span> · Cost: <span data-step-cost>{stepCost(s)}</span>
                                    </small>
                                )}
                                {s.approval && <small class="vp:block">Approval {stepApproval(s)}</small>}
                                {s.target?.link && link(s.target.link, "Open")}
                            </li>
                        ))}
                    </ol>
                )}
            </section>
        );
    };

    const eventDetail = () =>
        detail && (
            <section
                data-agent-event
                key={detail.e.id}
                tabindex="-1"
                oncreate={({ dom }: m.VnodeDOM) => (dom as HTMLElement).focus()}
                class="vp:my-3 vp:rounded-box vp:border vp:border-base-300 vp:p-4"
                aria-label={`Event ${detail.e.id}`}
            >
                <h4 class="vp:font-semibold">
                    #{detail.e.id} · {detail.e.source} from {detail.e.requester.name} · {STATE[detail.e.state]}
                </h4>
                <p class="vp:break-words">{detail.e.summary}</p>
                {detail.e.link && link(detail.e.link, "Open where it was asked")}
                {detail.e.error && <p data-error>{detail.e.error}</p>}
                {timelineView()}
                <h5 class="vp:mt-3 vp:font-semibold">Payload (untrusted content)</h5>
                <pre class="vp:max-h-48 vp:overflow-auto vp:whitespace-pre-wrap vp:break-words">{detail.e.payload ?? "Not kept."}</pre>
                <h5 class="vp:mt-3 vp:font-semibold">Reply</h5>
                <p class="vp:whitespace-pre-wrap vp:break-words">{detail.e.reply ?? "No reply."}</p>
                {detail.e.replyLink && link(detail.e.replyLink, "Open the reply")}
                <h5 class="vp:mt-3 vp:font-semibold">Chain</h5>
                <ol data-agent-chain>
                    {detail.chain.map((c) => (
                        <li>
                            Step {c.step}: {c.from} → {c.to} · {STATE[c.state]}
                            {c.error ? ` (${c.error})` : ""}
                            {c.summary && <small class="vp:block vp:break-words">{c.summary}</small>}
                        </li>
                    ))}
                </ol>
                <h5 class="vp:mt-3 vp:font-semibold">Audit trail</h5>
                <ul data-agent-trail>
                    {detail.trail.map((t) => (
                        <li>
                            {when(t.at)} · {t.action.replace("agent.", "")} · {t.by}
                        </li>
                    ))}
                </ul>
                {agent!.canManage && (detail.e.state == "failed" || detail.e.state == "pending") && (
                    <div class="vp:mt-3 vp:flex vp:gap-2">
                        {detail.e.state == "failed" && detail.e.error != "Loop stopped" && button("Retry", () => change(detail!.e.id, "retry"), "vp:btn-primary")}
                        {button("Dismiss", () => change(detail!.e.id, "dismiss"))}
                    </div>
                )}
            </section>
        );

    const queue = () => {
        const a = agent!;
        const rows = a.events.filter((x) => !filter || x.e.state == filter);
        const counts: Array<[State, number]> = [
            ["pending", a.counts.pending],
            ["in_progress", a.counts.inProgress],
            ["done", a.counts.done],
            ["failed", a.counts.failed],
        ];
        return (
            <div data-tab-body>
                <div data-agent-counts class="vp:my-3 vp:flex vp:flex-wrap vp:gap-2" role="group" aria-label="Filter by state">
                    {counts.map(([k, n]) => (
                        <button
                            type="button"
                            class={`vp:btn vp:btn-sm ${filter == k ? "vp:btn-primary" : ""}`}
                            aria-pressed={filter == k ? "true" : "false"}
                            onclick={() => (filter = filter == k ? "" : k)}
                        >
                            {STATE[k]} {n}
                        </button>
                    ))}
                </div>
                <div class="vp:overflow-x-auto">
                    <table data-am-table>
                        <thead>
                            <tr>
                                <th>Request</th>
                                <th>From</th>
                                <th>State</th>
                                <th>Received</th>
                            </tr>
                        </thead>
                        <tbody>
                            {!rows.length && (
                                <tr>
                                    <td colspan="4" data-empty>
                                        {filter ? "Nothing in this state." : "Nothing has woken this agent yet."}
                                    </td>
                                </tr>
                            )}
                            {rows.map(({ e, waiting }) => (
                                <tr data-agent-row={e.id}>
                                    <td>
                                        <button type="button" class="vp:link vp:text-left" aria-expanded={detail?.e.id == e.id ? "true" : "false"} onclick={() => open(e.id)}>
                                            {e.summary || e.source}
                                        </button>
                                        <small class="vp:block">{e.source}</small>
                                    </td>
                                    <td>{e.requester.name}</td>
                                    <td>
                                        {STATE[e.state]}
                                        {(waiting || e.error) && <small class="vp:block">{waiting || e.error}</small>}
                                    </td>
                                    <td>{when(e.createdAt)}</td>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                </div>
                {/* on its own: the panel is keyed (a new one takes focus) and keyed nodes cannot have unkeyed siblings */}
                <div>{eventDetail()}</div>
            </div>
        );
    };

    const triggers = () => {
        const a = agent!,
            s = schedule!;
        const field = (label: string, key: "cron" | "timeZone" | "rate", type = "text") => (
            <label class="vp:flex vp:flex-col vp:gap-1">
                <span>{label}</span>
                <input class="vp:input vp:input-sm" type={type} value={s[key]} oninput={(e: Event) => (s[key] = value(e))} />
            </label>
        );
        return (
            <fieldset data-tab-body disabled={!a.canManage}>
                {!a.canManage && <p data-hint>Only people who manage roles can change these.</p>}
                <ul data-agent-triggers class="vp:flex vp:flex-col vp:gap-4">
                    {TRIGGERS.map(([key, label, help]) => (
                        <li data-trigger={key}>
                            <label class="vp:flex vp:items-start vp:gap-3">
                                <input
                                    type="checkbox"
                                    role="switch"
                                    class="vp:toggle vp:toggle-sm vp:toggle-primary"
                                    checked={a.triggers[key]}
                                    disabled={busy}
                                    onchange={() => save({ [key]: !a.triggers[key] })}
                                />
                                <span>
                                    <b>{label}</b>
                                    <small class="vp:block">{help}</small>
                                </span>
                            </label>
                            {key == "email" && (
                                <p class="vp:ml-12">
                                    {a.mailbox ? <code>{a.mailbox}</code> : button("Create mailbox", () => act(() => api(`${base}/mailbox`, "POST", {})))}
                                </p>
                            )}
                            {key == "schedule" && a.triggers.schedule && (
                                <form
                                    class="vp:ml-12 vp:flex vp:flex-wrap vp:items-end vp:gap-2"
                                    onsubmit={(e: Event) => {
                                        e.preventDefault();
                                        save({ cron: s.cron, timeZone: s.timeZone });
                                    }}
                                >
                                    {field("Cron (five fields)", "cron")}
                                    {field("Time zone", "timeZone")}
                                    <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy}>
                                        Save schedule
                                    </button>
                                    {button("Run now", () => act(() => api(`${base}/run`, "POST", {})))}
                                    {a.nextRunAt && <small class="vp:w-full">Next run: {when(a.nextRunAt)}</small>}
                                </form>
                            )}
                            {key == "webhook" && a.triggers.webhook && (
                                <div class="vp:ml-12">
                                    {a.webhookUrl && (
                                        <p class="vp:break-all">
                                            <code>{a.webhookUrl}</code> {button("Copy address", () => copy(a.webhookUrl!), "vp:btn-xs")}
                                        </p>
                                    )}
                                    <small class="vp:block">
                                        Send the body with the header X-Signature-256: sha256=&lt;HMAC-SHA256 of the body, made with the signing secret&gt;.
                                    </small>
                                    {button(a.hasSecret ? "Replace signing secret" : "Create signing secret", () => {
                                        if (a.hasSecret && !confirm("The current secret stops working. Replace it?")) return;
                                        act(async () => {
                                            secret = (await api<{ secret: string }>(`${base}/webhook-secret`, "POST", {})).secret;
                                        });
                                    })}
                                    {secret && (
                                        <div data-secret-once>
                                            <p>Copy this secret now. It is not shown again.</p>
                                            <code data-secret-value class="vp:break-all">{secret}</code>
                                            {button("Copy secret", () => copy(secret), "vp:btn-xs")}
                                            {button("Done", () => (secret = ""), "vp:btn-xs vp:btn-primary")}
                                        </div>
                                    )}
                                </div>
                            )}
                        </li>
                    ))}
                </ul>
                <form
                    class="vp:mt-6 vp:flex vp:flex-wrap vp:items-end vp:gap-2"
                    onsubmit={(e: Event) => {
                        e.preventDefault();
                        save({ ratePerHour: Number(s.rate) });
                    }}
                >
                    {field("Events handed out per hour", "rate", "number")}
                    <button type="submit" class="vp:btn vp:btn-sm" disabled={busy}>
                        Save limit
                    </button>
                </form>
            </fieldset>
        );
    };

    const resumePanel = () =>
        resume && (
            <section data-agent-resume class="vp:my-3 vp:rounded-box vp:border vp:border-base-300 vp:p-4" aria-label="Resume agent">
                <h4 class="vp:font-semibold">Resume: choose what runs</h4>
                <p>Ticked requests run. The others are dismissed.</p>
                <ul>
                    {pending().map(({ e }) => (
                        <li>
                            <label class="vp:flex vp:gap-2">
                                <input
                                    type="checkbox"
                                    class="vp:checkbox vp:checkbox-sm"
                                    checked={!resume!.has(e.id)}
                                    onchange={() => (resume!.has(e.id) ? resume!.delete(e.id) : resume!.add(e.id))}
                                />
                                <span class="vp:break-words">
                                    {e.requester.name}: {e.summary}
                                </span>
                            </label>
                        </li>
                    ))}
                </ul>
                {!pending().length && <p>Nothing is waiting.</p>}
                <div class="vp:mt-3 vp:flex vp:gap-2">
                    {button(
                        "Resume agent",
                        () =>
                            act(async () => {
                                await api(`${base}/resume`, "POST", { dismiss: [...resume!] });
                                resume = null;
                            }),
                        "vp:btn-primary",
                    )}
                    {button("Cancel", () => (resume = null), "vp:btn-ghost")}
                </div>
            </section>
        );

    return {
        oninit: () => {
            load();
            // the queue moves while you watch it
            timer = window.setInterval(() => !busy && !resume && load(), 5000);
        },
        onremove: () => window.clearInterval(timer),
        view: () => {
            if (denied) return <div data-section data-agent-denied><p role="alert">{denied}</p></div>;
            if (!agent) return <div data-section><p class="vp:h-40 vp:skeleton" /></div>;
            const a = agent;
            return (
                <div data-section data-agent-page>
                    <nav data-crumbs>
                        {link("/access/agents", "Agents")} / <b>{a.name}</b>
                    </nav>
                    <header class="vp:flex vp:flex-wrap vp:items-center vp:gap-3">
                        <h2 class="vp:mr-auto">{a.name}</h2>
                        <label class="vp:flex vp:items-center vp:gap-2">
                            <input
                                type="checkbox"
                                role="switch"
                                data-agent-switch
                                class="vp:toggle vp:toggle-primary"
                                checked={a.isAgent}
                                disabled={busy || !a.canManage || (!a.agentAccount && !a.isAgent)}
                                onchange={() => save({ enabled: !a.isAgent })}
                            />
                            <span>AI agent</span>
                        </label>
                        {a.isAgent &&
                            a.canManage &&
                            (a.paused
                                ? button("Resume…", () => (resume = new Set()), "vp:btn-primary")
                                : button("Pause agent", () => act(() => api(`${base}/pause`, "POST", {}))))}
                    </header>
                    {error && <p data-error role="alert">{error}</p>}
                    {a.paused && <p data-hint role="status">Paused by an admin. New requests are kept and none is handed out.</p>}
                    {resumePanel()}
                    {!a.isAgent ? (
                        [
                            <p data-explain>
                                {a.agentAccount
                                    ? "Switch on “AI agent” to let people mention, mail and invite this agent, and to choose what wakes it."
                                    : "Only AI agents can have triggers. Add one under Access management → Agents."}
                            </p>,
                            // what the agent's role lets it call over MCP and REST does not depend on its triggers
                            a.agentAccount && (toolsAsked || (toolsAsked = (openTools(), true))) && (
                                <section aria-label="Tools">
                                    <h2 class="vp:text-lg vp:font-semibold">Tools</h2>
                                    {toolsTab()}
                                </section>
                            ),
                        ]
                    ) : (
                        [
                            <nav data-tabs role="tablist">
                                {(["queue", "triggers", "tools", "practice", "keys"] as const).map((k) => (
                                    <button type="button" role="tab" aria-selected={tab == k ? "true" : "false"} onclick={() => (k == "keys" ? keys() : k == "tools" ? openTools() : (tab = k))}>
                                        {k == "queue" ? "Queue" : k == "triggers" ? "Triggers" : k == "tools" ? "Tools" : k == "practice" ? "Practice" : "Keys"}
                                    </button>
                                ))}
                            </nav>,
                            tab == "queue" ? queue() : tab == "triggers" ? triggers() : tab == "tools" ? toolsTab() : tab == "practice" ? m(AgentPractice, { id: attrs.id, canRun: true }) : (
                                <div data-tab-body>
                                    <p>
                                        Client id <code>{a.clientId}</code>
                                    </p>
                                    {secretsError && <p data-error>{secretsError}</p>}
                                    {!secretsError && !secrets && <p>Loading…</p>}
                                    {secrets && !secrets.length && <p>No secrets yet.</p>}
                                    <ul data-secrets>
                                        {(secrets ?? []).map((s) => (
                                            <li data-state={s.state}>
                                                <b>{s.label}</b> <code>{s.hint}</code>{" "}
                                                <small>
                                                    {s.state} · expires {when(s.expiresAt)}
                                                </small>
                                            </li>
                                        ))}
                                    </ul>
                                    {button("Manage secrets in Agents", () => m.route.set("/access/agents"))}
                                </div>
                            ),
                        ]
                    )}
                </div>
            );
        },
    };
};
