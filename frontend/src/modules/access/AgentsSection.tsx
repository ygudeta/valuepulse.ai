import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { copy } from "@modules/auth/MfaPage";
import { AgentActivity } from "@modules/access/AgentActivity";
import { AgentProfileTab, type About } from "@modules/access/AgentSkills";
import { AgentHire, type Limits } from "@modules/access/AgentHire";
import { VoicePanel } from "@modules/access/VoiceSection";
import { AgentBudget } from "@modules/access/AgentBudget";

/**
 * Access management → Agents: AI agents as colleagues. Each has a title, an agent role (its team), a responsible person,
 * what it is for, and its own client credentials.
 */

type Secret = { id: string; label: string; hint: string; expiresAt: string; lastUsedAt?: string; state: "active" | "revoked" | "expired" };
type Activity = { at: string; event: string; actor: string; detail?: string | null };
type Agent = {
    id: string;
    clientId: string;
    name: string;
    shortName: string;
    title: string;
    role: { id: string; name?: string; areas: string[] };
    responsible?: { id: string; name: string; active: boolean } | null;
    needsResponsible: boolean;
    supervisor?: { id: string; name: string; active: boolean } | null;
    responsibilities: string;
    voice?: string | null;
    image?: string | null;
    status: string;
    lastUsedAt?: string | null;
    secrets: Secret[];
    extraAreas?: string[];
    activity?: Activity[];
    managerId?: string | null;
    managerName?: string | null;
    departmentId?: string | null;
    department?: string | null;
    dailyBudgetUsd?: number | null;
    spentTodayUsd?: number;
    spentMonthUsd?: number;
    budgetState?: "none" | "ok" | "warning" | "reached";
    pausedReason?: string | null;
    source?: Record<string, string> | null;
    about?: About | null;
};
type Option = { id: string; name: string };
type OrgNode = { id: string; name: string; kind: "person" | "agent"; department?: string | null; managerId?: string | null; status?: string | null };
type Form = {
    name: string;
    title: string;
    roleId: string;
    responsibleUserId: string;
    responsibilities: string;
    voice: string;
    picture: File | null;
    managerId: string;
    departmentId: string;
    budget: string;
    supervisorUserId: string;
};

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;
const MAX_PICTURE = 256 * 1024;
const readPicture = (file: File): Promise<string> =>
    new Promise((resolve, reject) => {
        const r = new FileReader();
        r.onload = () => resolve(String(r.result));
        r.onerror = () => reject(new Error($L.l6846));
        r.readAsDataURL(file);
    });
const face = (a: { name: string; image?: string | null }) => [
    a.name.trim().slice(0, 1).toUpperCase(),
    a.image ? <img src={a.image} alt="" onerror={(e: Event) => ((e.target as HTMLElement).style.display = "none")} /> : null,
];
const day = (s?: string | null) => (s ? new Date(s).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" }) : $L.l5543);
const moment = (s: string) => new Date(s).toLocaleString(undefined, { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" });
const voices = (): Option[] => [
    { id: "", name: $L.l6815 },
    { id: "af_heart", name: $L.l6816 },
    { id: "am_michael", name: $L.l6817 },
    { id: "bf_emma", name: $L.l6818 },
    { id: "bm_george", name: $L.l6819 },
];
const eventText = (e: string): string =>
    (
        ({
            created: $L.l6830,
            updated: $L.l6831,
            secret_issued: $L.l6832,
            secret_revoked: $L.l6833,
            signed_in: $L.l6834,
            sign_in_refused: $L.l6835,
            deactivated: $L.l6836,
            activated: $L.l6837,
            picture_changed: $L.l6838,
            hired: $L.l6879,
            budget_changed: $L.l6880,
            responsible_changed: $L.l6881,
            manager_changed: $L.l6882,
            retired: $L.l6872,
        }) as Record<string, string>
    )[e] ?? e;
const blank = (): Form => ({
    name: "",
    title: "",
    roleId: "",
    responsibleUserId: "",
    responsibilities: "",
    voice: "",
    picture: null,
    managerId: "",
    departmentId: "",
    budget: "",
    supervisorUserId: "",
});
const usd = (n?: number | null) => `$${(n ?? 0).toFixed(2)}`;
const statusText = (a: Agent) =>
    a.status == "retired" ? $L.l6872 : a.pausedReason == "responsible_inactive" ? $L.l6871 : a.status == "active" ? $L.l6813 : $L.l6814;
const budgetText = (a: Agent) => `${usd(a.spentTodayUsd)} / ${a.dailyBudgetUsd == null ? $L.l6868 : usd(a.dailyBudgetUsd)}`;
const budgetChip = (a: Agent) =>
    a.budgetState == "warning" || a.budgetState == "reached" ? (
        <span data-chip-needs data-budget={a.budgetState}>
            <i class="vp:i-[hugeicons--alert-02]" aria-hidden="true" /> {a.budgetState == "reached" ? $L.l6870 : $L.l6869}
        </span>
    ) : null;

/** Each person or agent with who reports to them, the reports grouped by department. */
const orgBranch = (nodes: OrgNode[], node: OrgNode, seen: Set<string>): m.Children => {
    seen.add(node.id);
    const reports = nodes.filter((n) => n.managerId == node.id && !seen.has(n.id));
    const departments = [...new Set(reports.map((n) => n.department || $L.l6883))].sort();
    return (
        <li data-org-node={node.id}>
            {node.kind == "agent" ? <i class="vp:i-[hugeicons--robot-01]" aria-hidden="true" /> : <i class="vp:i-[hugeicons--user]" aria-hidden="true" />}{" "}
            <b>{node.name}</b>
            {node.status == "inactive" ? <small> · {$L.l6814}</small> : null}
            {departments.map((d) => (
                <div data-org-department={d}>
                    <small>{d}</small>
                    <ul>{reports.filter((n) => (n.department || $L.l6883) == d).map((n) => orgBranch(nodes, n, seen))}</ul>
                </div>
            ))}
        </li>
    );
};
const orgChart = (nodes: OrgNode[]) => {
    const seen = new Set<string>();
    const roots = nodes.filter((n) => !nodes.some((other) => other.id == n.managerId));
    return <ul data-org-chart>{roots.map((n) => orgBranch(nodes, n, seen))}</ul>;
};
const value = (e: Event) => (e.target as HTMLInputElement).value;
/** A new secret or an error must be seen and announced where it appears, however far down the list that is. */
const reveal = ({ dom }: { dom: Element }) => {
    (dom as HTMLElement).focus({ preventScroll: true });
    (dom as HTMLElement).scrollIntoView?.({ block: "center" }); // "nearest" left the panel's button under the fold
};

export const AgentsSection: m.ClosureComponent = () => {
    let list: Agent[] = [],
        canEdit = false,
        tokenUrl = "",
        roles: Option[] = [],
        people: Option[] = [],
        departments: Option[] = [],
        org: OrgNode[] | null = null,
        showOrg = false,
        loaded = false,
        error = "",
        formError = "",
        busy = false,
        hiring: "" | "catalog" | "hire" = "",
        limits: Limits | undefined,
        editing = false,
        form = blank(),
        shown: { agentId: string; clientId: string; secret: string } | null = null,
        rowError: { id: string; text: string } | null = null,
        // a link from a budget notice opens that agent: /access/agents?open=<id>
        open: string | null = /^\d+$/.test(String(m.route.param("open") ?? "")) ? String(m.route.param("open")) : null,
        detail: Agent | null = null;

    const load = async () => {
        try {
            const r = await api<{ agents: Agent[]; canEdit: boolean; tokenUrl: string; departments?: Option[]; limits?: Limits }>("/access/agents");
            list = r.agents;
            limits = r.limits;
            departments = r.departments ?? [];
            if (showOrg) org = (await api<{ nodes: OrgNode[] }>("/access/agents/orgchart")).nodes;
            canEdit = r.canEdit;
            tokenUrl = r.tokenUrl;
            if (canEdit) {
                const all = await api<Option[]>("/access/roles");
                roles = all.filter((x) => x.name.startsWith("Agent · "));
                const users = await api<Array<Option & { status: string }>>("/access/users");
                people = users.filter((u) => u.status == "active" && u.name != "ValuePulse support");
            }
            detail = open ? await api<Agent>(`/access/agents/${open}`) : null;
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        } finally {
            loaded = true;
            m.redraw();
        }
    };
    load();

    /** @param row the agent whose row was clicked: its errors show there, not at the top of the section */
    const act = async (fn: () => Promise<void>, row?: string) => {
        const from = document.activeElement as HTMLElement | null;
        busy = true;
        error = "";
        formError = "";
        rowError = null;
        try {
            await fn();
            await load();
        } catch (e: any) {
            const text = e?.response?.message || $L.l104;
            if (row) rowError = { id: row, text };
            else formError = error = text;
        } finally {
            busy = false;
            m.redraw.sync();
            // buttons are disabled while busy, which drops keyboard focus: give it back unless something took it
            if (row && (!document.activeElement || document.activeElement == document.body))
                (from?.isConnected ? from : document.querySelector<HTMLElement>(`[data-agent-detail="${row}"] [data-new-secret]`))?.focus();
        }
    };
    const toggle = async (id: string) => {
        open = open == id ? null : id;
        tab = "access";
        detail = null;
        editing = false;
        rowError = null;
        if (open) await load();
        m.redraw();
    };
    const setPicture = async (id: string, file: File) => {
        if (file.size > MAX_PICTURE) throw { response: { message: $L.l6845 } };
        await api(`/access/agents/${id}/avatar`, "PUT", { image: await readPicture(file) });
    };
    const curl = (clientId: string, secret: string) =>
        `curl -s -X POST ${tokenUrl} \\\n  -d grant_type=client_credentials \\\n  -d client_id=${clientId} \\\n  -d client_secret=${secret}`;

    const problem = () =>
        !form.title.trim()
              ? $L.l6841
              : !form.roleId
                ? $L.l6842
                : !form.responsibleUserId
                  ? $L.l6843
                  : form.budget.trim() && !(Number(form.budget) >= 0)
                    ? $L.l6885
                    : "";
    const body = () => ({
        title: form.title.trim(),
        roleId: Number(form.roleId),
        responsibleUserId: form.responsibleUserId ? Number(form.responsibleUserId) : null,
        supervisorUserId: Number(form.supervisorUserId), // 0 means none
        responsibilities: form.responsibilities,
        voice: form.voice,
        // 0, "" and -1 mean "none" to the API
        managerId: Number(form.managerId || 0),
        departmentId: form.departmentId,
        dailyBudgetUsd: form.budget.trim() ? Number(form.budget) : -1,
    });
    const hired = (r: { agent: { id: string; clientId: string }; secret: string }, picture: File | null) => {
        shown = { agentId: r.agent.id, clientId: r.agent.clientId, secret: r.secret };
        hiring = "";
        // the agent exists now: a picture that can't be stored is reported without hiding its secret
        act(async () => {
            if (picture) await setPicture(r.agent.id, picture);
        });
    };
    const save = (a: Agent) => (e: Event) => {
        e.preventDefault();
        formError = problem();
        if (formError) return;
        act(async () => {
            const b = body();
            await api(`/access/agents/${a.id}`, "PATCH", {
                ...b,
                title: b.title || null,
                name: form.name.trim() == a.shortName ? null : form.name.trim(),
            });
            editing = false;
        });
    };
    const startEdit = (a: Agent) => {
        editing = true;
        formError = "";
        form = {
            name: a.shortName,
            title: a.title,
            roleId: roles.some((r) => r.id == a.role.id) ? a.role.id : "",
            responsibleUserId: a.responsible?.active ? a.responsible.id : "",
            // kept even when that person has left, so saving something else never removes them unnoticed
            supervisorUserId: a.supervisor?.id ?? "",
            responsibilities: a.responsibilities,
            voice: a.voice ?? "",
            picture: null,
            managerId: a.managerId && a.managerId != a.responsible?.id ? a.managerId : "",
            departmentId: a.departmentId ?? "",
            budget: a.dailyBudgetUsd == null ? "" : String(a.dailyBudgetUsd),
        };
        if (!form.roleId) form.roleId = a.role.id;
    };

    /** The people to choose from, plus the current supervisor when that account is no longer active. */
    const supervisors = (current?: Agent["supervisor"]): Option[] =>
        current && !people.some((p) => p.id == current.id) ? [{ id: current.id, name: `${current.name} (${$L.l9078})` }, ...people] : people;

    const fields = (current?: Agent["supervisor"]) => [
        <label>
            <span>{$L.l5524}</span>
            <input
                class="vp:input vp:input-sm"
                name="name"
                maxlength="60"
                value={form.name}
                oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                oninput={(e: Event) => (form.name = value(e))}
            />
        </label>,
        <label>
            <span>{$L.l6804}</span>
            <input class="vp:input vp:input-sm" name="title" maxlength="80" value={form.title} oninput={(e: Event) => (form.title = value(e))} />
        </label>,
        <label>
            <span>{$L.l6805}</span>
            <select class="vp:select vp:select-sm" name="team" value={form.roleId} onchange={(e: Event) => (form.roleId = value(e))}>
                <option value="">{$L.l6821}</option>
                {roles.map((r) => (
                    <option value={r.id}>{r.name}</option>
                ))}
            </select>
        </label>,
        !roles.length && (
            <p data-error>
                {$L.l6822}{" "}
                <a href="#" onclick={(e: Event) => (e.preventDefault(), m.route.set("/access/roles"))}>
                    {$L.l036}
                </a>
            </p>
        ),
        <label>
            <span>{$L.l6806}</span>
            <select class="vp:select vp:select-sm" name="responsible" value={form.responsibleUserId} onchange={(e: Event) => (form.responsibleUserId = value(e))}>
                <option value="">{$L.l6821}</option>
                {people.map((p) => (
                    <option value={p.id}>{p.name}</option>
                ))}
            </select>
        </label>,
        <label>
            <span>{$L.l6862}</span>
            <select class="vp:select vp:select-sm" name="manager" value={form.managerId} onchange={(e: Event) => (form.managerId = value(e))}>
                <option value="">{$L.l6863}</option>
                {[...people, ...list.filter((x) => x.status != "retired" && x.id != open)].map((p) => (
                    <option value={p.id}>{p.name}</option>
                ))}
            </select>
        </label>,
        <label>
            <span>{$L.l6864}</span>
            <select class="vp:select vp:select-sm" name="department" value={form.departmentId} onchange={(e: Event) => (form.departmentId = value(e))}>
                <option value="">{$L.l6883}</option>
                {departments.map((d) => (
                    <option value={d.id}>{d.name}</option>
                ))}
            </select>
        </label>,
        <label>
            <span>{$L.l6865}</span>
            <input
                class="vp:input vp:input-sm"
                type="number"
                name="budget"
                min="0"
                step="0.5"
                value={form.budget}
                oninput={(e: Event) => (form.budget = value(e))}
            />
            {Number(form.budget) > 0 ? <small data-worst-case>{$L.l6884.replace("%amount%", usd(Number(form.budget) * 31))}</small> : null}
        </label>,
        <label>
            <span>{$L.l9075}</span>
            <select
                class="vp:select vp:select-sm"
                name="supervisor"
                aria-describedby="agent-supervisor-hint"
                value={form.supervisorUserId}
                onchange={(e: Event) => (form.supervisorUserId = value(e))}
            >
                <option value="">{$L.l9076}</option>
                {supervisors(current).map((p) => (
                    <option value={p.id}>{p.name}</option>
                ))}
            </select>
            <small id="agent-supervisor-hint">{$L.l9077}</small>
        </label>,
        <label>
            <span>{$L.l6807}</span>
            <textarea
                class="vp:textarea vp:textarea-sm"
                name="responsibilities"
                rows="3"
                maxlength="2000"
                value={form.responsibilities}
                oninput={(e: Event) => (form.responsibilities = value(e))}
            />
        </label>,
        <label>
            <span>{$L.l6808}</span>
            <select class="vp:select vp:select-sm" name="voice" value={form.voice} onchange={(e: Event) => (form.voice = value(e))}>
                {voices().map((v) => (
                    <option value={v.id}>{v.name}</option>
                ))}
            </select>
        </label>,
        formError && (
            <p data-error role="alert" tabindex={-1} oncreate={reveal}>
                {formError}
            </p>
        ),
    ];

    const secretPanel = (s: NonNullable<typeof shown>) => (
        <div data-secret-once role="status" tabindex={-1} oncreate={reveal}>
            <h4>
                <i class="vp:i-[hugeicons--alert-02]" aria-hidden="true" /> {$L.l5528}
            </h4>
            <p>{$L.l5529}</p>
            <dl>
                <dt>{$L.l5530}</dt>
                <dd>
                    <code data-client-id>{s.clientId}</code>
                </dd>
                <dt>{$L.l5531}</dt>
                <dd>
                    <code data-secret-value>{s.secret}</code>
                    <button type="button" class="vp:btn vp:btn-xs" aria-label={$L.l6854} onclick={() => copy(s.secret)}>
                        <i class="vp:i-[hugeicons--copy-01]" aria-hidden="true" />
                    </button>
                </dd>
            </dl>
            <pre>{curl(s.clientId, s.secret)}</pre>
            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-secret-done onclick={() => (shown = null)}>
                {$L.l6858}
            </button>
        </div>
    );
    /** The secret sits in its agent's open row when there is one, otherwise at the top (a new agent, a closed row). */
    const secretInRow = () => !!shown && open == shown.agentId && detail?.id == shown.agentId;

    /** An agent's details: its access (profile, secrets, activity) or its voice (natural voice profile). */
    let tab: "access" | "voice" = "access";
    const view = (a: Agent) =>
        tab == "voice" ? (
            <div data-agent-detail={a.id}>
                {tabs()}
                {m(VoicePanel, { agent: { id: a.id, name: a.name } })}
            </div>
        ) : (
            accessView(a)
        );
    const viewWork = () =>
        $U.auth.can("read", "work") && open ? (
            <p data-view-work>{m(m.route.Link, { href: `/agents/${open}`, class: "vp:btn vp:btn-xs" }, "View work")}</p>
        ) : null;
    const tabs = () => [viewWork(), tabList()];
    const tabList = () => (
        <div role="tablist" data-integration-tabs>
            <button type="button" role="tab" data-tab="access" aria-selected={tab == "access" ? "true" : "false"} onclick={() => (tab = "access")}>
                Access
            </button>
            <button type="button" role="tab" data-tab="voice" aria-selected={tab == "voice" ? "true" : "false"} onclick={() => (tab = "voice")}>
                Voice
            </button>
        </div>
    );
    const accessView = (a: Agent) => (
        <div data-agent-detail={a.id}>
            {tabs()}
            {/* who may open it is decided there: people who manage roles, and the responsible person */}
            <a
                class="vp:link"
                data-agent-queue-link
                href={`/access/agents/${a.id}`}
                onclick={(e: Event) => (e.preventDefault(), m.route.set(`/access/agents/${a.id}`))}
            >
                Triggers and queue
            </a>
            {editing ? (
                <form data-integration-form novalidate onsubmit={save(a)}>
                    {fields(a.supervisor)}
                    <footer>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => ((editing = false), (formError = ""))}>
                            {$L.l080}
                        </button>
                        <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy}>
                            {$L.l6847}
                        </button>
                    </footer>
                </form>
            ) : (
                <dl data-agent-profile>
                    <dt>{$L.l6811}</dt>
                    <dd data-agent-status>{statusText(a)}</dd>
                    <dt>{$L.l6806}</dt>
                    <dd>{a.responsible?.name ?? $L.l6829}</dd>
                    <dt>{$L.l6862}</dt>
                    <dd>{a.managerName}</dd>
                    <dt>{$L.l6864}</dt>
                    <dd>{a.department ?? $L.l6883}</dd>
                    <dt>{$L.l6886}</dt>
                    <dd data-agent-budget>
                        {budgetText(a)} {budgetChip(a)}
                    </dd>
                    <dt>{$L.l9075}</dt>
                    <dd data-agent-supervisor>{a.supervisor ? `${a.supervisor.name}${a.supervisor.active ? "" : ` (${$L.l9078})`}` : $L.l9076}</dd>
                    <dt>{$L.l6807}</dt>
                    <dd>{a.responsibilities || $L.l6823}</dd>
                    <dt>{$L.l6824}</dt>
                    <dd>
                        {$L.l6825.replace("%role%", a.role.name ?? "")}
                        {a.role.areas.length ? ` (${a.role.areas.join(", ")})` : ""}
                        {a.extraAreas?.length ? <p data-extra-access>{$L.l6859.replace("%areas%", a.extraAreas.join(", "))}</p> : null}
                    </dd>
                    <dt>{$L.l6826}</dt>
                    <dd>{$L.l6827}</dd>
                    <dt>{$L.l6808}</dt>
                    <dd>{voices().find((v) => v.id == (a.voice ?? ""))?.name}</dd>
                    <dt>{$L.l5530}</dt>
                    <dd>
                        <code>{a.clientId}</code>
                    </dd>
                </dl>
            )}
            {m(AgentProfileTab, { agentId: a.id, canEdit: canEdit && a.status != "retired", source: a.source, about: a.about })}
            {a.status != "retired" && m(AgentBudget, { agentId: a.id })}
            <h4>{$L.l5532}</h4>
            <ul data-secrets>
                {a.secrets.map((s) => (
                    <li data-state={s.state}>
                        <span>
                            <b>{s.label}</b> <code>{s.hint}</code>
                        </span>
                        <small>{s.state == "active" ? `${$L.l5541} ${day(s.expiresAt)} · ${$L.l5542} ${day(s.lastUsedAt)}` : s.state == "revoked" ? $L.l6848 : $L.l6849}</small>
                        {canEdit && s.state == "active" && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-xs vp:btn-ghost"
                                aria-label={`${$L.l5534} ${s.label} ${s.hint}`}
                                disabled={busy}
                                onclick={() => confirm($L.l5539) && act(() => api(`/access/agents/${a.id}/secrets/${s.id}`, "DELETE"), a.id)}
                            >
                                {$L.l5534}
                            </button>
                        )}
                    </li>
                ))}
            </ul>
            {canEdit && a.status != "retired" && (
                <div data-integration-actions>
                    <button type="button" class="vp:btn vp:btn-sm" data-edit disabled={busy} onclick={() => startEdit(a)}>
                        <i class="vp:i-[hugeicons--edit-02]" aria-hidden="true" /> {$L.l6850}
                    </button>
                    <span data-picture-add>
                        <button
                            type="button"
                            class="vp:btn vp:btn-sm"
                            disabled={busy}
                            onclick={(e: Event) => ((e.currentTarget as HTMLElement).nextElementSibling as HTMLInputElement | null)?.click()}
                        >
                            <i class="vp:i-[hugeicons--image-01]" aria-hidden="true" /> {a.image ? $L.l6852 : $L.l6851}
                        </button>
                        <input
                            type="file"
                            accept="image/png,image/jpeg"
                            class="vp:sr-only"
                            tabindex={-1}
                            aria-hidden="true"
                            onchange={(e: Event) => {
                                const input = e.target as HTMLInputElement;
                                const file = input.files?.[0];
                                input.value = "";
                                if (file) act(() => setPicture(a.id, file), a.id);
                            }}
                        />
                    </span>
                    {a.image && (
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={busy} onclick={() => act(() => api(`/access/agents/${a.id}/avatar`, "DELETE"), a.id)}>
                            {$L.l6853}
                        </button>
                    )}
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm"
                        data-new-secret
                        disabled={busy}
                        onclick={() => {
                            shown = null; // a second new secret gets its own panel, focused again
                            act(async () => {
                                const r = await api<{ secret: string }>(`/access/agents/${a.id}/secrets`, "POST", {});
                                shown = { agentId: a.id, clientId: a.clientId, secret: r.secret };
                            }, a.id);
                        }}
                    >
                        <i class="vp:i-[hugeicons--key-01]" aria-hidden="true" /> {$L.l5533}
                    </button>
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm"
                        data-status-toggle
                        disabled={busy}
                        onclick={() => act(() => api(`/access/agents/${a.id}/${a.status == "active" ? "pause" : "resume"}`, "POST", {}), a.id)}
                    >
                        {a.status == "active" ? $L.l6873 : $L.l6874}
                    </button>
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm vp:btn-ghost"
                        data-retire
                        disabled={busy}
                        onclick={() => confirm($L.l6876.replace("%name%", a.name)) && act(() => api(`/access/agents/${a.id}/retire`, "POST", {}), a.id)}
                    >
                        {$L.l6875}
                    </button>
                </div>
            )}
            {rowError?.id == a.id && (
                <p data-error data-row-error role="alert" tabindex={-1} oncreate={reveal}>
                    {rowError.text}
                </p>
            )}
            {shown && shown.agentId == a.id && secretInRow() && secretPanel(shown)}
            {/* what it did (the audit log, so only for those who may read it), then what happened to its account */}
            {(canEdit || $U.auth.can($A.permissions.companyUpdate, $A.scopes.company)) && m(AgentActivity, { agentId: a.id })}
            <h4>{$L.l6861}</h4>
            <ol data-agent-history>
                {(a.activity ?? []).map((x) => (
                    <li>
                        <time datetime={x.at}>{moment(x.at)}</time>
                        <span>
                            <b>{eventText(x.event)}</b>
                            {x.detail ? ` · ${x.detail}` : ""}
                        </span>
                        <small>{x.actor}</small>
                    </li>
                ))}
            </ol>
        </div>
    );

    return {
        view: () => (
            <div data-section data-integrations data-agents>
                <header data-section-head>
                    <h2>{$L.l6800}</h2>
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm vp:btn-ghost"
                        data-org-toggle
                        aria-pressed={showOrg ? "true" : "false"}
                        onclick={() => {
                            showOrg = !showOrg;
                            if (showOrg) load();
                        }}
                    >
                        <i class="vp:i-[hugeicons--hierarchy]" aria-hidden="true" /> {showOrg ? $L.l6878 : $L.l6877}
                    </button>
                    {canEdit && !hiring && (
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" data-catalog-open onclick={() => (hiring = "catalog")}>
                            {$L.l9059}
                        </button>
                    )}
                    {canEdit && !hiring && (
                        <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" data-new-agent onclick={() => ((hiring = "hire"), (editing = false))}>
                            <i class="vp:i-[hugeicons--add-01]" aria-hidden="true" /> {$L.l9060}
                        </button>
                    )}
                </header>
                <p data-explain>{$L.l6801}</p>
                {limits?.agentLimit != null && (
                    <p data-agent-limit>{$L.l9066.replace("%used%", String(limits.agentsCounted)).replace("%limit%", String(limits.agentLimit))}</p>
                )}
                {limits?.monthlySpendUsd != null && (
                    <p data-spend-limit data-budget={limits.spentMonthUsd >= limits.monthlySpendUsd ? "reached" : limits.spentMonthUsd >= limits.monthlySpendUsd * 0.8 ? "warning" : "ok"}>
                        {$L.l9067.replace("%used%", usd(limits.spentMonthUsd)).replace("%limit%", usd(limits.monthlySpendUsd))}
                        {limits.spentMonthUsd >= limits.monthlySpendUsd * 0.8 ? ` · ${limits.spentMonthUsd >= limits.monthlySpendUsd ? $L.l6870 : $L.l6869}` : ""}
                    </p>
                )}
                {error && !editing && (
                    <p data-error role="alert">
                        {error}
                    </p>
                )}

                {shown && !secretInRow() && secretPanel(shown)}

                {hiring &&
                    m(AgentHire, {
                        mode: hiring,
                        people,
                        managers: [...people, ...list.filter((x) => x.status != "retired")],
                        departments,
                        limits,
                        onhired: hired,
                        onhire: () => (hiring = "hire"),
                        oncancel: () => (hiring = ""),
                    })}

                {showOrg && (org ? orgChart(org) : <p class="vp:h-6 vp:skeleton" />)}

                <table data-am-table class={showOrg ? "vp:hidden" : undefined}>
                    <thead>
                        <tr>
                            <th>{$L.l6810}</th>
                            <th>{$L.l6805}</th>
                            <th>{$L.l6806}</th>
                            <th>{$L.l6811}</th>
                            <th>{$L.l6866}</th>
                            <th>{$L.l6867}</th>
                            <th>{$L.l6812}</th>
                        </tr>
                    </thead>
                    <tbody>
                        {!loaded ? (
                            <tr>
                                <td colspan="7">
                                    <p class="vp:h-6 vp:skeleton" />
                                </td>
                            </tr>
                        ) : !list.length ? (
                            <tr>
                                <td colspan="7" data-empty>
                                    {$L.l6820}
                                </td>
                            </tr>
                        ) : (
                            list.map((a) => [
                                <tr data-integration={a.id} data-agent={a.id} data-off={a.status != "active" ? "true" : undefined} onclick={() => toggle(a.id)}>
                                    <td>
                                        <span data-integration-face data-avatar class="vp:mr-2 vp:h-6 vp:w-6 vp:align-middle" aria-hidden="true">
                                            {face(a)}
                                        </span>
                                        <button type="button" data-agent-open aria-expanded={open == a.id ? "true" : "false"}>
                                            <b>{a.name}</b>
                                        </button>
                                    </td>
                                    <td>{a.role.name}</td>
                                    <td>
                                        {a.needsResponsible ? (
                                            <span data-chip-needs>
                                                <i class="vp:i-[hugeicons--alert-02]" aria-hidden="true" /> {$L.l6829}
                                            </span>
                                        ) : (
                                            a.responsible?.name
                                        )}
                                    </td>
                                    <td>{statusText(a)}</td>
                                    <td>
                                        {budgetText(a)} {budgetChip(a)}
                                    </td>
                                    <td>{usd(a.spentMonthUsd)}</td>
                                    <td>{day(a.lastUsedAt)}</td>
                                </tr>,
                                open == a.id && (
                                    <tr data-integration-detail>
                                        <td colspan="7">{detail && detail.id == a.id ? view(detail) : <p class="vp:h-6 vp:skeleton" />}</td>
                                    </tr>
                                ),
                            ])
                        )}
                    </tbody>
                </table>
            </div>
        ),
    };
};
