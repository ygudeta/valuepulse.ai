import m from "mithril";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";

/** Sandboxes: the computers agents work in. /sandboxes lists and configures them, /sandboxes/:id shows one. */

type Sandbox = {
    id: string;
    agentName: string;
    taskKey: string;
    taskTitle: string;
    templateName: string;
    hostName: string;
    branch: string;
    state: string;
    step?: string;
    reason?: string;
    stopReason?: string;
    cpu: number;
    memoryMb: number;
    createdAt: string;
    endedAt?: string;
    stopsAt?: string;
    cpuPercent?: number;
    memoryUsed?: string;
    recordingState?: string;
    savedFiles?: number;
};
type Detail = {
    sandbox: Sandbox;
    commands: Array<{ id: string; command: string; output: string; truncated: boolean; exitCode?: number; durationMs: number; startedAt: string }>;
    files: Array<{ id: string; kind: string; path: string; size: number }>;
    diskEnforcement?: string;
};
type Access = { canManage: boolean; canSee: boolean; providers: Array<{ key: string; label: string; available: boolean }> };
type Host = { id: string; name: string; provider: string; ratePerHour: number; testOk?: boolean; testMessage?: string; cpuCapacity: number; memoryMbCapacity: number };
type Template = Record<string, any> & { id: string; name: string };
type Quota = { subject: number; name: string; limit?: Record<string, any>; use?: Record<string, number> };

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;

const problem = (e: any) => e?.response?.message || "That didn't work. Try again.";
const when = (s?: string) => (s ? new Date(s).toLocaleString() : "—");
const age = (from: string, to = Date.now()) => {
    const minutes = Math.max(0, Math.floor((to - new Date(from).getTime()) / 60000));
    return minutes < 60 ? `${minutes} min` : `${Math.floor(minutes / 60)} h ${minutes % 60} min`;
};
const left = (s?: string) => {
    if (!s) return "—";
    const seconds = Math.max(0, Math.round((new Date(s).getTime() - Date.now()) / 1000));
    return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;
};

const table = (label: string, heads: Array<string>, rows: Array<m.Children>, empty: string) =>
    rows.length ? (
        <table data-sandbox-table aria-label={label}>
            <thead>
                <tr>
                    {heads.map((h) => (
                        <th scope="col">{h}</th>
                    ))}
                </tr>
            </thead>
            <tbody>{rows}</tbody>
        </table>
    ) : (
        <p>{empty}</p>
    );

const field = (label: string, name: string, attrs: Record<string, any> = {}, error = "") => (
    <label>
        <span>{label}</span>
        {attrs.rows ? <textarea name={name} {...attrs} /> : <input name={name} {...attrs} />}
        {error && <em role="alert">{error}</em>}
    </label>
);

/** The values of a form, by field name. */
const values = (e: Event) => {
    e.preventDefault();
    return Object.fromEntries(new FormData(e.target as HTMLFormElement).entries()) as Record<string, string>;
};
const optional = (s: string) => (s === "" ? null : Number(s));

/** What was typed into each form. A redraw writes `value` back into the field, so it has to be what the person typed. */
const drafts = () => {
    let all: Record<string, Record<string, string>> = {};
    return {
        value: (form: string, name: string, saved: string | number) => all[form]?.[name] ?? saved,
        keep: (form: string) => (e: Event) => {
            const input = e.target as HTMLInputElement;
            if (input.name) (all[form] ??= {})[input.name] = input.value;
        },
        clear: (form?: string) => {
            if (form === undefined) all = {};
            else delete all[form];
        },
    };
};

const List: m.ClosureComponent<{ access: Access }> = ({ attrs: { access } }) => {
    let tab = "Running",
        rows: Array<Sandbox> = [],
        hosts: Array<Host> = [],
        templates: Array<Template> = [],
        quotas: Array<Quota> = [],
        error = "",
        fieldError: { field?: string; message?: string } = {},
        stopping = "",
        editing: Template | null = null,
        timer: any;
    const typed = drafts();

    const run = async (fn: () => Promise<unknown>) => {
        error = "";
        fieldError = {};
        try {
            await fn();
        } catch (e: any) {
            if (e?.response?.field) fieldError = e.response;
            else error = problem(e);
        }
        m.redraw();
    };
    const load = () =>
        run(async () => {
            const current = tab;
            if (current == "Running" || current == "History") {
                const list = await api<Array<Sandbox>>(`/sandboxes?history=${current == "History"}`);
                if (current == tab) rows = list;
            }
            if (current == "Hosts" || current == "Templates") hosts = await api<Array<Host>>("/sandbox-hosts");
            if (current == "Templates") templates = await api<Array<Template>>("/sandbox-templates");
            if (current == "Quotas") quotas = await api<Array<Quota>>("/sandbox-quotas");
        });
    const open = (next: string) => {
        tab = next;
        rows = [];
        stopping = "";
        editing = null;
        typed.clear();
        load();
    };

    const sandboxes = () => {
        const running = tab == "Running";
        return table(
            tab,
            running
                ? ["Agent", "Task", "Age", "CPU", "Memory", "Stops in", "State", "Template and host", "Actions"]
                : ["Agent", "Task", "Template", "Ran", "State", "What happened", "Saved files", "Actions"],
            rows.map((s) => (
                <tr key={s.id}>
                    <td>{s.agentName}</td>
                    <td>
                        {s.taskKey} {s.taskTitle}
                    </td>
                    {running
                        ? [
                              <td>{age(s.createdAt)}</td>,
                              <td>{s.cpuPercent == null ? "—" : `${s.cpuPercent}%`}</td>,
                              <td>{s.memoryUsed ?? `— / ${s.memoryMb} MB`}</td>,
                              <td>{left(s.stopsAt)}</td>,
                              <td>{s.step ? `${s.state}: ${s.step}` : s.state}</td>,
                              <td>
                                  {s.templateName} on {s.hostName}
                              </td>,
                          ]
                        : [
                              <td>{s.templateName}</td>,
                              <td>{s.endedAt ? age(s.createdAt, new Date(s.endedAt).getTime()) : "—"}</td>,
                              <td>{s.state}</td>,
                              <td>{s.stopReason || s.reason}</td>,
                              <td>{s.savedFiles ?? 0}</td>,
                          ]}
                    <td>
                        {m(m.route.Link, { href: `/sandboxes/${s.id}` }, "Open")}
                        {running && access.canManage && s.state != "Needs attention" && (
                            <button type="button" onclick={() => (stopping = stopping == s.id ? "" : s.id)}>
                                Stop
                            </button>
                        )}
                        {running && access.canManage && s.state == "Needs attention" && (
                            <button
                                type="button"
                                onclick={() =>
                                    confirm("Discard this sandbox? Its unsaved work will be lost.") &&
                                    run(async () => {
                                        await api(`/sandboxes/${s.id}/discard?confirm=true`, "POST");
                                        await load();
                                    })
                                }
                            >
                                Discard
                            </button>
                        )}
                        {stopping == s.id && (
                            <form
                                onsubmit={(e: Event) => {
                                    const v = values(e);
                                    run(async () => {
                                        await api(`/sandboxes/${s.id}/stop`, "POST", { reason: v.reason });
                                        stopping = "";
                                        await load();
                                    });
                                }}
                            >
                                {field("Reason for stopping", "reason", { required: true, maxlength: 200 })}
                                <button type="submit">Confirm stop</button>
                            </form>
                        )}
                    </td>
                </tr>
            )),
            running ? "No sandboxes are running." : "Nothing has run yet.",
        );
    };

    const hostTab = () => [
        table(
            "Hosts",
            ["Name", "Provider", "State", "Capacity", "Rate per hour", "Actions"],
            [
                ...hosts.map((h) => (
                    <tr key={h.id}>
                        <td>{h.name}</td>
                        <td>{access.providers.find((p) => p.key == h.provider)?.label}</td>
                        <td>{h.testOk == null ? "Not tested" : h.testOk ? "Ready" : h.testMessage}</td>
                        <td>{h.testOk ? `${h.cpuCapacity} CPU, ${h.memoryMbCapacity} MB` : "—"}</td>
                        <td>{h.ratePerHour.toFixed(2)}</td>
                        <td>
                            <button
                                type="button"
                                onclick={() =>
                                    run(async () => {
                                        await api(`/sandbox-hosts/${h.id}/test`, "POST");
                                        await load();
                                    })
                                }
                            >
                                Test
                            </button>
                        </td>
                    </tr>
                )),
                ...access.providers
                    .filter((p) => !p.available)
                    .map((p) => (
                        <tr key={p.key}>
                            <td>—</td>
                            <td>{p.label}</td>
                            <td>Not configured</td>
                            <td>—</td>
                            <td>—</td>
                            <td />
                        </tr>
                    )),
            ],
            "No hosts yet.",
        ),
        <p data-sandbox-note>Containers share the host's kernel. Do not run untrusted third-party code on a shared host.</p>,
        <form
            data-sandbox-form
            aria-label="Add host"
            oninput={typed.keep("host")}
            onsubmit={(e: Event) => {
                const v = values(e),
                    form = e.target as HTMLFormElement;
                run(async () => {
                    await api("/sandbox-hosts", "POST", { name: v.name, provider: "local-docker", ratePerHour: Number(v.rate) });
                    typed.clear("host");
                    form.reset();
                    await load();
                });
            }}
        >
            <h3>Add a Local Docker host</h3>
            {field("Name", "name", { required: true, maxlength: 80, value: typed.value("host", "name", "") })}
            {field("Rate per hour", "rate", { type: "number", min: 0, step: "0.01", value: typed.value("host", "rate", "0") })}
            <button type="submit">Save host</button>
        </form>,
    ];

    const appLines = (t: Template | null) => (t?.apps ?? []).map((a: any) => `${a.Name ?? a.name} | ${a.Port ?? a.port} | ${a.HealthPath ?? a.healthPath} | ${a.Command ?? a.command}`).join("\n");

    const templateTab = () => {
        const t = editing;
        const err = (name: string) => (fieldError.field == name ? fieldError.message! : "");
        const form = t?.id ?? "new";
        const value = (name: string, fallback: string | number = "") => ({ value: typed.value(form, name, t?.[name] ?? fallback) });
        const chosen = (name: string, fallback: string) => String(typed.value(form, name, t?.[name] ?? fallback));
        return [
            table(
                "Templates",
                ["Name", "Image", "CPU", "Memory", "Network", "Actions"],
                templates.map((x) => (
                    <tr key={x.id}>
                        <td>{x.name}</td>
                        <td>{x.image}</td>
                        <td>{x.cpu}</td>
                        <td>{x.memoryMb} MB</td>
                        <td>{x.network}</td>
                        <td>
                            <button type="button" onclick={() => (typed.clear(), (editing = x))}>
                                Edit
                            </button>
                        </td>
                    </tr>
                )),
                "No templates yet.",
            ),
            // keyed so that Edit fills a fresh form; in its own list, because siblings must all be keyed or none
            [<form
                key={t?.id ?? "new"}
                data-sandbox-form
                aria-label="Template"
                oninput={typed.keep(form)}
                onsubmit={(e: Event) => {
                    const v = values(e),
                        element = e.target as HTMLFormElement;
                    const apps = v.apps
                        .split("\n")
                        .filter((line) => line.trim())
                        .map((line) => {
                            const [name, port, healthPath, ...command] = line.split("|").map((part) => part.trim());
                            return { name: name ?? "", port: Number(port), healthPath: healthPath ?? "", command: command.join("|") };
                        });
                    run(async () => {
                        await api("/sandbox-templates", "POST", {
                            ...v,
                            id: t?.id,
                            cpu: Number(v.cpu),
                            memoryMb: Number(v.memoryMb),
                            diskMb: Number(v.diskMb),
                            idleMinutes: Number(v.idleMinutes),
                            timeLimitMinutes: Number(v.timeLimitMinutes),
                            apps,
                        });
                        typed.clear(form);
                        element.reset();
                        editing = null;
                        await load();
                    });
                }}
            >
                <h3>{t ? `Edit ${t.name}` : "New template"}</h3>
                {field("Name", "name", { required: true, ...value("name") }, err("name"))}
                <label>
                    <span>Host</span>
                    <select name="hostId" required>
                        {hosts.map((h) => (
                            <option value={h.id} selected={chosen("hostId", hosts[0]?.id ?? "") == h.id}>
                                {h.name}
                            </option>
                        ))}
                    </select>
                </label>
                {field("Image (pinned tag or digest)", "image", { required: true, ...value("image") }, err("image"))}
                {field("CPU", "cpu", { type: "number", step: "0.1", min: 0.1, ...value("cpu", 1) }, err("cpu"))}
                {field("Memory (MB)", "memoryMb", { type: "number", ...value("memoryMb", 1024) }, err("memoryMb"))}
                {field("Disk (MB)", "diskMb", { type: "number", ...value("diskMb", 4096) }, err("diskMb"))}
                <label>
                    <span>Network</span>
                    <select name="network">
                        {[
                            ["none", "None"],
                            ["allowlist", "Allow list"],
                            ["open", "Open"],
                        ].map(([key, label]) => (
                            <option value={key} selected={chosen("network", "allowlist") == key}>
                                {label}
                            </option>
                        ))}
                    </select>
                </label>
                {field("Allowed hosts, one per line (used by Allow list)", "allowedHosts", { rows: 3, ...value("allowedHosts") }, err("allowedHosts"))}
                {field("Idle timeout (minutes)", "idleMinutes", { type: "number", ...value("idleMinutes", 15) }, err("idleMinutes"))}
                {field("Time limit (minutes)", "timeLimitMinutes", { type: "number", ...value("timeLimitMinutes", 120) }, err("timeLimitMinutes"))}
                {field("Repository (https)", "repository", { required: true, ...value("repository") }, err("repository"))}
                {field("Default branch", "branch", value("branch", "main"), err("branch"))}
                {field("Setup commands, one per line", "setupCommands", { rows: 3, ...value("setupCommands") })}
                {field("App processes, one per line: name | port | health path | command", "apps", { rows: 3, value: typed.value(form, "apps", appLines(t)) }, err("apps"))}
                {field("Paths to save on release, one per line", "savePaths", { rows: 2, ...value("savePaths") }, err("savePaths"))}
                <p data-sandbox-note>Databases for sandboxes are not available yet: a sandbox starts without any.</p>
                <button type="submit">Save template</button>
            </form>],
        ];
    };

    const limits: Array<[string, string, string]> = [
        ["maxAtOnce", "At once", "atOnce"],
        ["maxCpu", "CPU", "cpu"],
        ["maxMemoryMb", "Memory (MB)", "memoryMb"],
        ["hoursPerMonth", "Hours per month", "hours"],
        ["spendPerMonth", "Spend per month", "spend"],
    ];
    const quotaTab = () =>
        quotas.map((q) => (
            <form
                key={q.subject}
                data-sandbox-form
                aria-label={`Limits: ${q.name}`}
                oninput={typed.keep(`quota ${q.subject}`)}
                onsubmit={(e: Event) => {
                    const v = values(e);
                    run(async () => {
                        await api("/sandbox-quotas", "POST", { subject: q.subject, ...Object.fromEntries(limits.map(([key]) => [key, optional(v[key])])) });
                        typed.clear(`quota ${q.subject}`);
                        await load();
                    });
                }}
            >
                <h3>{q.name}</h3>
                {limits.map(([key, label, used]) =>
                    field(q.use ? `${label} (in use: ${q.use[used]})` : label, key, { type: "number", min: 0, step: "any", value: typed.value(`quota ${q.subject}`, key, q.limit?.[key] ?? ""), placeholder: "No limit" }),
                )}
                <button type="submit">Save limits</button>
            </form>
        ));

    load();
    // live figures; only the running list refreshes itself, so nothing typed into a form is lost
    timer = setInterval(() => tab == "Running" && !stopping && load(), 5000);

    return {
        onremove: () => clearInterval(timer),
        view: () => (
            <section>
                <nav aria-label="Sandbox sections">
                    {(access.canManage ? ["Running", "History", "Hosts", "Templates", "Quotas"] : ["Running", "History"]).map((name) => (
                        <button type="button" aria-current={tab == name ? "page" : undefined} onclick={() => open(name)}>
                            {name}
                        </button>
                    ))}
                </nav>
                {error && <p role="alert">{error}</p>}
                {tab == "Hosts" ? hostTab() : tab == "Templates" ? templateTab() : tab == "Quotas" ? quotaTab() : sandboxes()}
            </section>
        ),
    };
};

const One: m.ClosureComponent<{ id: string }> = ({ attrs: { id } }) => {
    let data: Detail | null = null,
        error = "";
    const load = async () => {
        try {
            data = await api<Detail>(`/sandboxes/${encodeURIComponent(id)}`);
            error = "";
        } catch (e: any) {
            data = null;
            error = problem(e);
        }
        m.redraw();
    };
    const videos: Record<string, string> = {};
    const fetchFile = async (fileId: string) => {
        const res = await fetch(`${$V.api.endpoints.root}/sandboxes/${id}/files/${fileId}`, { credentials: "include" });
        if (res.ok) return URL.createObjectURL(await res.blob());
        $U.toast.open({ type: "error", message: "The download didn't work." });
        return null;
    };
    const play = async (fileId: string) => {
        const url = await fetchFile(fileId);
        if (url) videos[fileId] = url;
        m.redraw();
    };
    const download = async (fileId: string, path: string) => {
        const url = await fetchFile(fileId);
        if (!url) return;
        const a = document.createElement("a");
        a.href = url;
        a.download = path.split("/").pop() || "file";
        a.click();
        setTimeout(() => URL.revokeObjectURL(a.href), 1000);
    };
    load();
    const timer = setInterval(() => data && ["Starting", "Ready", "Stopping"].includes(data.sandbox.state) && load(), 5000);

    return {
        onremove: () => {
            clearInterval(timer);
            Object.values(videos).forEach((url) => URL.revokeObjectURL(url));
        },
        view: () => {
            const s = data?.sandbox;
            const facts: Array<[string, m.Children]> = s
                ? [
                      ["Agent", s.agentName],
                      ["State", s.step ? `${s.state}: ${s.step}` : s.state],
                      ["Why", s.stopReason || s.reason || "—"],
                      ["Branch", s.branch],
                      ["Template", `${s.templateName} on ${s.hostName}`],
                      ["Limits", `${s.cpu} CPU, ${s.memoryMb} MB memory`],
                      ["Disk", data!.diskEnforcement ?? "—"],
                      ["Started", when(s.createdAt)],
                      ["Ended", when(s.endedAt)],
                      ["Stops in", left(s.stopsAt)],
                      ["Recording", s.recordingState === "Waiting" ? "Waiting for the host's recorder" : s.recordingState || "—"],
                  ]
                : [];
            return (
                <section>
                    {m(m.route.Link, { href: "/sandboxes" }, "All sandboxes")}
                    {error && <p role="alert">{error}</p>}
                    {s && [
                        <h2>
                            {s.taskKey} {s.taskTitle}
                        </h2>,
                        <dl>
                            {facts.map(([term, value]) => [<dt>{term}</dt>, <dd>{value}</dd>])}
                        </dl>,
                        <h3>Commands</h3>,
                        data!.commands.length ? (
                            data!.commands.map((c) => (
                                <article key={c.id}>
                                    <p>
                                        <code>{c.command}</code> · exit {c.exitCode ?? "—"} · {c.durationMs} ms · {when(c.startedAt)}
                                    </p>
                                    <pre>{c.output}</pre>
                                    {c.truncated && <p>The output was cut at 1 MB.</p>}
                                </article>
                            ))
                        ) : (
                            <p>No commands yet.</p>
                        ),
                        <h3>Files</h3>,
                        table(
                            "Files",
                            ["Kind", "Path", "Size", "Actions"],
                            data!.files.map((f) => (
                                <tr key={f.id}>
                                    <td>{f.kind == "patch" ? "Unsaved work" : f.kind == "saved" ? "Saved" : f.kind == "recording" ? "Recording" : "Uploaded"}</td>
                                    <td>{f.path}</td>
                                    <td>{f.size} bytes</td>
                                    <td>
                                        <button type="button" onclick={() => download(f.id, f.path)}>
                                            Download
                                        </button>
                                        {f.kind == "recording" &&
                                            (videos[f.id] ? (
                                                <video controls src={videos[f.id]} aria-label={f.path} style="display:block;max-width:100%" />
                                            ) : (
                                                <button type="button" onclick={() => play(f.id)}>
                                                    Play
                                                </button>
                                            ))}
                                    </td>
                                </tr>
                            )),
                            "No files yet.",
                        ),
                    ]}
                </section>
            );
        },
    };
};

export const SandboxesPage: m.ClosureComponent = () => {
    let access: Access | null = null,
        error = "";
    api<Access>("/sandboxes/access")
        .then((a) => (access = a))
        .catch((e) => (error = problem(e)))
        .finally(() => m.redraw());
    return {
        view: () => {
            const id = m.route.param("id");
            return m(
                PageWrapper,
                { className: "SandboxesPage" },
                <main data-sandboxes>
                    <h1>Sandboxes</h1>
                    {error && <p role="alert">{error}</p>}
                    {access &&
                        (id
                            ? // keyed so another sandbox gets a fresh page; in its own list, because siblings must all be keyed or none
                              [m(One, { key: id, id })]
                            : access.canSee
                              ? m(List, { access })
                              : m("p", { role: "status" }, "You don't have access to sandboxes. Ask an administrator for the Use or Manage sandboxes permission."))}
                </main>,
            );
        },
    };
};
