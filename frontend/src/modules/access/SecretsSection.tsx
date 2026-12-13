import m from "mithril";
import { $U } from "@core/utilities";

/**
 * Access management → Secrets: the credential vault. A value is typed once (create, rotate) and never comes back:
 * no call this screen makes returns one.
 */

type Person = { id: string; name: string; kind: "user" | "agent" | "integration"; active?: boolean };
type Flags = { endingSoon: number; neverUsed: number; deactivatedGrantees: number; ownerDeactivated: boolean; pendingRequests: number };
type Row = {
    id: string;
    name: string;
    description?: string;
    canManage: boolean;
    revoked: boolean;
    owner?: Person;
    version?: number;
    grants?: number;
    flags?: Flags;
    myGrants: Array<{ purpose: string; startsAt: string; endsAt: string }>;
};
type Grant = {
    id: string;
    grantee: Person;
    purpose: string;
    startsAt: string;
    endsAt: string;
    state: "active" | "upcoming" | "expired" | "revoked";
    lastReadAt?: string;
    lastReadVersion?: number;
    read: "never" | "current" | "older";
};
type Detail = {
    id: string;
    name: string;
    description?: string;
    owner: Person;
    version: number;
    rotatedAt: string;
    revokedAt?: string;
    canChangeOwner: boolean;
    grants: Array<Grant>;
    requests: Array<{ id: string; requester: Person; purpose: string; hours: number; createdAt: string }>;
};
type Entry = { at: string; who?: Person; action: string; allowed: boolean; reason?: string; address?: string; channel?: string; version?: number; purpose?: string };

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;
const when = (s?: string) => (s ? new Date(s).toLocaleString(undefined, { month: "short", day: "numeric", year: "numeric", hour: "2-digit", minute: "2-digit" }) : "—");
const input = (e: Event) => (e.target as HTMLInputElement).value;
const link = (href: string, label: string) => (
    <a href={href} class="vp:link vp:font-medium" onclick={(e: Event) => (e.preventDefault(), m.route.set(href))}>
        {label}
    </a>
);
const kindLabel = (p: Person) => (p.kind == "agent" ? "AI agent" : p.kind == "integration" ? "Integration" : "Person");
const who = (p?: Person) =>
    p ? (
        <span>
            {p.name}
            <small>
                {kindLabel(p)}
                {p.active === false ? " · deactivated" : ""}
            </small>
        </span>
    ) : (
        "—"
    );
const ACTIONS: Record<string, string> = {
    "vault.fetch": "Read value",
    "vault.create": "Stored",
    "vault.update": "Changed details",
    "vault.rotate": "Rotated",
    "vault.revoke": "Revoked secret",
    "vault.grant": "Granted access",
    "vault.grant.revoke": "Revoked access",
    "vault.request": "Asked for access",
    "vault.approve": "Approved request",
    "vault.decline": "Declined request",
    "vault.view": "Opened the secret",
    "vault.log": "Opened the access log",
};
const REASONS: Record<string, string> = {
    not_granted: "not granted",
    not_started: "not started",
    expired: "expired",
    grant_revoked: "grant revoked",
    secret_revoked: "secret revoked",
    token_required: "API token required",
    unreadable: "could not be decrypted",
    denied: "no permission",
    already_waiting: "a request is already waiting",
};
const PRESETS: Array<[string, number]> = [
    ["1 hour", 1],
    ["1 day", 24],
    ["30 days", 24 * 30],
];
// yyyy-MM-ddTHH:mm in the browser's own time, what a datetime-local input takes
const local = (d: Date) => new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 16);

export const SecretsSection: m.ClosureComponent<{ id?: string }> = (initial) => {
    const id = initial.attrs.id;
    let rows: Array<Row> = [],
        canCreate = false,
        detail: Detail | null = null,
        log: Array<Entry> = [],
        people: Array<Person> = [],
        tab: "access" | "log" = "access",
        form: "create" | "grant" | "rotate" | "ask" | null = null,
        f = { name: "", value: "", description: "", ownerUserId: "", userId: "", purpose: "", startsAt: "", endsAt: "", hours: "1" },
        loaded = false,
        busy = false,
        notice = "",
        error = "";

    const load = async () => {
        try {
            if (id) {
                detail = await api<Detail>(`/vault/secrets/${id}`);
                if (tab == "log") log = await api<Array<Entry>>(`/vault/secrets/${id}/log`);
                if (!people.length) people = await api<Array<Person>>("/vault/people");
            } else {
                const r = await api<{ secrets: Array<Row>; canCreate: boolean }>("/vault/secrets");
                rows = r.secrets;
                canCreate = r.canCreate;
                if (canCreate && !people.length) people = await api<Array<Person>>("/vault/people");
            }
        } catch (e: any) {
            error = e?.response?.message || "The vault could not be loaded.";
        } finally {
            loaded = true;
            m.redraw();
        }
    };
    load();

    const open = (kind: typeof form) => {
        form = form == kind ? null : kind;
        error = notice = "";
        f = { name: "", value: "", description: "", ownerUserId: "", userId: "", purpose: "", startsAt: "", endsAt: "", hours: "1" };
    };
    const act = async (fn: () => Promise<unknown>, done = "") => {
        busy = true;
        error = notice = "";
        try {
            await fn();
            form = null;
            f.value = "";
            notice = done;
            await load();
        } catch (e: any) {
            error = e?.response?.message || "That did not work.";
        } finally {
            busy = false;
            m.redraw();
        }
    };
    const submit = (fn: () => Promise<unknown>, done: string) => (e: Event) => {
        e.preventDefault();
        act(fn, done);
    };
    const footer = (label: string) => (
        <footer>
            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (form = null)}>
                Cancel
            </button>
            <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy}>
                {label}
            </button>
        </footer>
    );
    const field = (label: string, control: m.Children, hint?: string) => (
        <label>
            <span>{label}</span>
            {control}
            {hint && <small>{hint}</small>}
        </label>
    );
    const text = (key: "name" | "description" | "purpose", attrs: Record<string, unknown> = {}) => (
        <input class="vp:input vp:input-sm" {...attrs} value={f[key]} oninput={(e: Event) => (f[key] = input(e))} />
    );
    const secretInput = () => (
        <input class="vp:input vp:input-sm" type="password" name="secret-value" autocomplete="new-password" value={f.value} oninput={(e: Event) => (f.value = input(e))} />
    );
    const pick = (key: "ownerUserId" | "userId", list: Array<Person>) => (
        <select class="vp:select vp:select-sm" value={f[key]} onchange={(e: Event) => (f[key] = input(e))}>
            <option value="">—</option>
            {list.map((p) => (
                <option value={p.id}>
                    {p.name} ({kindLabel(p)})
                </option>
            ))}
        </select>
    );
    const messages = () => [
        error && (
            <p data-error role="alert">
                {error}
            </p>
        ),
        notice && (
            <p data-hint role="status">
                {notice}
            </p>
        ),
    ];
    const chips = (r: Row) =>
        r.revoked ? (
            <span data-chip="revoked">Revoked</span>
        ) : (
            r.flags && [
                r.flags.pendingRequests > 0 && <span data-chip="request">{r.flags.pendingRequests} waiting for a decision</span>,
                r.flags.endingSoon > 0 && <span data-chip="warn">{r.flags.endingSoon} ending within 7 days</span>,
                r.flags.neverUsed > 0 && <span data-chip="warn">{r.flags.neverUsed} never used</span>,
                r.flags.deactivatedGrantees > 0 && <span data-chip="warn">{r.flags.deactivatedGrantees} deactivated grantee</span>,
                r.flags.ownerDeactivated && <span data-chip="warn">Owner deactivated</span>,
            ]
        );

    const listView = () => (
        <div data-section data-vault>
            <header data-section-head>
                <h2>Secrets</h2>
                <div class="vp:flex vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => open("ask")}>
                        Ask for access
                    </button>
                    {canCreate && (
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" onclick={() => open("create")}>
                            <i class="vp:i-[hugeicons--add-01]" /> New secret
                        </button>
                    )}
                </div>
            </header>
            <p data-explain>
                API keys, tokens and passwords for people and AI agents. A value is typed once and never shown again here; code that has been granted access fetches it at run
                time with POST /vault/fetch and its API token. Every read is recorded.
            </p>
            {messages()}
            {form == "create" && (
                <form
                    data-vault-form
                    aria-label="New secret"
                    onsubmit={submit(async () => {
                        await api("/vault/secrets", "POST", { name: f.name, value: f.value, description: f.description, ownerUserId: Number(f.ownerUserId) });
                    }, "Secret stored. Its value will not be shown again.")}
                >
                    {field("Name", text("name", { autocomplete: "off", placeholder: "billing-api-key" }), "a-z, 0-9, dot, dash or underscore. It cannot be changed.")}
                    {field("Value", secretInput(), "Encrypted when saved. It is never shown again.")}
                    {field("Description", text("description", { maxlength: 200 }))}
                    {field(
                        "Owner",
                        pick(
                            "ownerUserId",
                            people.filter((p) => p.kind == "user"),
                        ),
                        "A person who answers for this secret.",
                    )}
                    {footer("Save secret")}
                </form>
            )}
            {form == "ask" && (
                <form
                    data-vault-form
                    aria-label="Ask for access"
                    onsubmit={submit(async () => {
                        await api("/vault/requests", "POST", { name: f.name, purpose: f.purpose, hours: Number(f.hours) });
                    }, "Sent. If there is a secret of that name, its owner will see your request. A request already waiting is not changed.")}
                >
                    {field("Secret name", text("name", { autocomplete: "off" }))}
                    {field("Purpose", text("purpose", { maxlength: 200 }))}
                    {field("Hours", <input class="vp:input vp:input-sm" type="number" min="1" max="8760" value={f.hours} oninput={(e: Event) => (f.hours = input(e))} />)}
                    {footer("Send request")}
                </form>
            )}
            <table data-am-table>
                <thead>
                    <tr>
                        <th>Name</th>
                        <th>Owner</th>
                        <th>Access</th>
                        <th>Needs attention</th>
                    </tr>
                </thead>
                <tbody>
                    {!loaded ? (
                        <tr>
                            <td colspan="4">
                                <p class="vp:h-6 vp:skeleton" />
                            </td>
                        </tr>
                    ) : !rows.length ? (
                        <tr>
                            <td colspan="4">
                                <p data-none>No secrets to show. You see the ones you own or have been granted.</p>
                            </td>
                        </tr>
                    ) : (
                        rows.map((r) => (
                            <tr key={r.id} data-secret={r.name}>
                                <td>
                                    {r.canManage ? (
                                        link(`/access/secrets/${r.id}`, r.name)
                                    ) : (
                                        <b>{r.name}</b>
                                    )}
                                    <small>{r.description}</small>
                                </td>
                                <td>{r.owner ? who(r.owner) : "—"}</td>
                                <td>
                                    {r.canManage && (
                                        <small>
                                            {r.grants} current grant{r.grants == 1 ? "" : "s"} · version {r.version}
                                        </small>
                                    )}
                                    {r.myGrants.map((g) => (
                                        <small>
                                            Yours: {g.purpose} · until {when(g.endsAt)}
                                        </small>
                                    ))}
                                </td>
                                <td data-flags>{chips(r)}</td>
                            </tr>
                        ))
                    )}
                </tbody>
            </table>
        </div>
    );

    const grantsView = (d: Detail) => [
        d.requests.length > 0 && (
            <table data-am-table aria-label="Access requests">
                <thead>
                    <tr>
                        <th>Asking</th>
                        <th>Purpose</th>
                        <th>For</th>
                        <th />
                    </tr>
                </thead>
                <tbody>
                    {d.requests.map((r) => (
                        <tr key={r.id}>
                            <td data-person>{who(r.requester)}</td>
                            <td>{r.purpose}</td>
                            <td>
                                {r.hours} hour{r.hours == 1 ? "" : "s"}
                            </td>
                            <td class="vp:text-right">
                                <button type="button" class="vp:btn vp:btn-xs vp:btn-primary" disabled={busy} onclick={() => act(() => api(`/vault/secrets/${d.id}/requests/${r.id}/approve`, "POST"), "Approved.")}>
                                    Approve
                                </button>{" "}
                                <button type="button" class="vp:btn vp:btn-xs" disabled={busy} onclick={() => act(() => api(`/vault/secrets/${d.id}/requests/${r.id}/decline`, "POST"), "Declined.")}>
                                    Decline
                                </button>
                            </td>
                        </tr>
                    ))}
                </tbody>
            </table>
        ),
        <table data-am-table aria-label="Grants">
            <thead>
                <tr>
                    <th>Who</th>
                    <th>Purpose</th>
                    <th>From – until</th>
                    <th>State</th>
                    <th>Last read</th>
                    <th />
                </tr>
            </thead>
            <tbody>
                {!d.grants.length ? (
                    <tr>
                        <td colspan="6">
                            <p data-none>Nobody has access yet.</p>
                        </td>
                    </tr>
                ) : (
                    d.grants.map((g) => (
                        <tr key={g.id} data-grant={g.state}>
                            <td data-person>{who(g.grantee)}</td>
                            <td>{g.purpose}</td>
                            <td>
                                {when(g.startsAt)}
                                <small class="vp:block">until {when(g.endsAt)}</small>
                            </td>
                            <td>{g.state}</td>
                            <td data-read={g.read}>
                                {g.read == "never" ? (
                                    "Never read"
                                ) : (
                                    <span>
                                        {g.read == "current" ? "Current version" : "Older version"} (v{g.lastReadVersion})<small class="vp:block">{when(g.lastReadAt)}</small>
                                    </span>
                                )}
                            </td>
                            <td class="vp:text-right">
                                {(g.state == "active" || g.state == "upcoming") && !d.revokedAt && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-xs"
                                        disabled={busy}
                                        aria-label={`Revoke access of ${g.grantee.name}`}
                                        onclick={() => confirm("Revoke this access? The next read will be refused.") && act(() => api(`/vault/secrets/${d.id}/grants/${g.id}/revoke`, "POST"), "Access revoked.")}
                                    >
                                        Revoke
                                    </button>
                                )}
                            </td>
                        </tr>
                    ))
                )}
            </tbody>
        </table>,
    ];

    const logView = () => (
        <table data-am-table aria-label="Access log">
            <thead>
                <tr>
                    <th>When</th>
                    <th>Who</th>
                    <th>What</th>
                    <th>Result</th>
                    <th>From</th>
                    <th>Version</th>
                    <th>Purpose</th>
                </tr>
            </thead>
            <tbody>
                {log.map((e) => (
                    <tr data-allowed={String(e.allowed)}>
                        <td>{when(e.at)}</td>
                        <td data-person>{who(e.who)}</td>
                        <td>{ACTIONS[e.action] || e.action}</td>
                        <td>{e.allowed ? "Allowed" : `Refused: ${REASONS[e.reason || ""] || e.reason}`}</td>
                        <td>
                            {e.address || "—"}
                            <small class="vp:block">{e.channel == "ui" ? "browser" : e.channel}</small>
                        </td>
                        <td>{e.version ? `v${e.version}` : "—"}</td>
                        <td>{e.purpose || "—"}</td>
                    </tr>
                ))}
            </tbody>
        </table>
    );

    const detailView = () => {
        const d = detail;
        return (
            <div data-section data-vault>
                <p data-crumbs>
                    {link("/access/secrets", "Secrets")} / <b>{d?.name}</b>
                </p>
                {messages()}
                {!d ? (
                    !loaded && <p class="vp:h-6 vp:skeleton" />
                ) : (
                    [
                        <header data-section-head>
                            <h2>{d.name}</h2>
                            {!d.revokedAt && (
                                <div class="vp:flex vp:gap-2">
                                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" onclick={() => open("grant")}>
                                        Grant access
                                    </button>
                                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => open("rotate")}>
                                        Rotate
                                    </button>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-sm vp:btn-ghost vp:text-error"
                                        onclick={() =>
                                            confirm("Revoke this secret? Its value is erased, every read is refused and the name is not reused.") &&
                                            act(() => api(`/vault/secrets/${d.id}/revoke`, "POST"), "Secret revoked.")
                                        }
                                    >
                                        Revoke secret
                                    </button>
                                </div>
                            )}
                        </header>,
                        <p data-explain>
                            {d.description}
                            <br />
                            Owner: {d.owner.name} · Version {d.version} · last set {when(d.rotatedAt)}
                            {d.revokedAt ? ` · Revoked ${when(d.revokedAt)}` : ""}
                        </p>,
                        d.canChangeOwner && !d.revokedAt && (
                            <label class="vp:flex vp:items-center vp:gap-2 vp:text-sm">
                                Change owner
                                <select
                                    class="vp:select vp:select-sm vp:w-auto"
                                    value={d.owner.id}
                                    onchange={(e: Event) => act(() => api(`/vault/secrets/${d.id}`, "PATCH", { ownerUserId: Number(input(e)) }), "Owner changed.")}
                                >
                                    {people
                                        .filter((p) => p.kind == "user")
                                        .map((p) => (
                                            <option value={p.id}>{p.name}</option>
                                        ))}
                                </select>
                            </label>
                        ),
                        form == "grant" && (
                            <form
                                data-vault-form
                                aria-label="Grant access"
                                onsubmit={submit(
                                    () =>
                                        api(`/vault/secrets/${d.id}/grants`, "POST", {
                                            userId: Number(f.userId),
                                            purpose: f.purpose,
                                            startsAt: f.startsAt ? new Date(f.startsAt).toISOString() : null,
                                            endsAt: f.endsAt ? new Date(f.endsAt).toISOString() : null,
                                        }),
                                    "Access granted.",
                                )}
                            >
                                {field("Person or agent", pick("userId", people))}
                                {field("Purpose", text("purpose", { maxlength: 200 }), "Shown with every read.")}
                                {field("Starts (empty: now)", <input class="vp:input vp:input-sm" type="datetime-local" value={f.startsAt} onchange={(e: Event) => (f.startsAt = input(e))} />)}
                                {field("Ends", <input class="vp:input vp:input-sm" type="datetime-local" name="ends" value={f.endsAt} onchange={(e: Event) => (f.endsAt = input(e))} />)}
                                <div class="vp:flex vp:gap-2" role="group" aria-label="End presets">
                                    {PRESETS.map(([label, hours]) => (
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-xs"
                                            onclick={() => (f.endsAt = local(new Date((f.startsAt ? new Date(f.startsAt).getTime() : Date.now()) + hours * 3600000)))}
                                        >
                                            {label}
                                        </button>
                                    ))}
                                </div>
                                {footer("Grant")}
                            </form>
                        ),
                        form == "rotate" && (
                            <form data-vault-form aria-label="Rotate" onsubmit={submit(() => api(`/vault/secrets/${d.id}/rotate`, "POST", { value: f.value }), "Rotated. The next read gets the new value.")}>
                                {field("New value", secretInput(), "This stores the new value; change it at the other service yourself.")}
                                {footer("Save new value")}
                            </form>
                        ),
                        <div role="tablist" class="vp:flex vp:gap-2">
                            {(["access", "log"] as const).map((t) => (
                                <button
                                    type="button"
                                    role="tab"
                                    aria-selected={String(tab == t)}
                                    class={`vp:btn vp:btn-sm ${tab == t ? "vp:btn-active" : "vp:btn-ghost"}`}
                                    onclick={() => ((tab = t), (error = notice = ""), load())}
                                >
                                    {t == "access" ? "Access" : "Access log"}
                                </button>
                            ))}
                        </div>,
                        tab == "access" ? grantsView(d) : logView(),
                    ]
                )}
            </div>
        );
    };

    return { view: () => (id ? detailView() : listView()) };
};
