import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { copy } from "@modules/auth/MfaPage";

/** Access management → Integrations: service principals (client id + secrets, a role, status). */

type Secret = { id: string; label: string; hint: string; createdAt: string; expiresAt: string; lastUsedAt?: string; state: "active" | "revoked" | "expired" };
type Integration = {
    id: string;
    clientId: string;
    name: string;
    description?: string;
    image?: string | null;
    status: string;
    role: { id: string; name?: string };
    owner?: string;
    ownerId?: string;
    supervisorId?: string;
    createdAt: string;
    lastUsedAt?: string;
    secrets: Array<Secret>;
};
type Role = { id: string; name: string; permissions: number };

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;
const MAX_PICTURE = 256 * 1024;
/** AI agents and their roles belong to Access management → Agents; the API refuses both here. */
const isAiAgent = (name: string) => name.trim().toLowerCase().endsWith("(ai agent)");
const isAgentRole = (name: string) => name.trim().startsWith("Agent · ");
const readPicture = (file: File): Promise<string> =>
    new Promise((resolve, reject) => {
        const r = new FileReader();
        r.onload = () => resolve(String(r.result));
        r.onerror = () => reject(new Error("That file could not be read."));
        r.readAsDataURL(file);
    });
const face = (i: { name: string; image?: string | null }) => [
    i.name.trim().slice(0, 1).toUpperCase(),
    i.image ? <img src={i.image} alt="" onerror={(e: Event) => ((e.target as HTMLElement).style.display = "none")} /> : null,
];
const fmt = (s?: string) => (s ? new Date(s).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" }) : $L.l5543);

export const IntegrationsSection: m.ClosureComponent = () => {
    let list: Array<Integration> = [],
        canEdit = false,
        tokenUrl = "",
        roles: Array<Role> = [],
        people: Array<{ id: string; name: string; status: string }> = [],
        loaded = false,
        error = "",
        busy = false,
        creating = false,
        form = { name: "", description: "", roleId: "" },
        shown: { clientId: string; secret: string } | null = null,
        open: string | null = null;
    const load = async () => {
        try {
            const r = await api<{ integrations: Array<Integration>; canEdit: boolean; tokenUrl: string }>("/access/integrations");
            list = r.integrations;
            canEdit = r.canEdit;
            tokenUrl = r.tokenUrl;
            if (canEdit && !roles.length) roles = await api<Array<Role>>("/access/roles");
            if (canEdit && !people.length) people = (await api<typeof people>("/access/users")).filter((u) => u.status === "active");
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        } finally {
            loaded = true;
            m.redraw();
        }
    };
    load();
    const act = async (fn: () => Promise<void>) => {
        busy = true;
        error = "";
        try {
            await fn();
            await load();
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        } finally {
            busy = false;
            m.redraw();
        }
    };
    const curl = (clientId: string, secret: string) =>
        `curl -s -X POST ${tokenUrl} \\\n  -d grant_type=client_credentials \\\n  -d client_id=${clientId} \\\n  -d client_secret=${secret}`;
    return {
        view: () => (
            <div data-section data-integrations>
                <header data-section-head>
                    <h2>{$L.l5521}</h2>
                    {canEdit && !creating && (
                        <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={() => ((creating = true), (form = { name: "", description: "", roleId: "" }))}>
                            <i class="vp:i-[hugeicons--add-01]" /> {$L.l5523}
                        </button>
                    )}
                </header>
                <p data-explain>{$L.l5522}</p>
                {error && <p data-error>{error}</p>}

                {shown && (
                    <div data-secret-once>
                        <h4>
                            <i class="vp:i-[hugeicons--alert-02]" /> {$L.l5528}
                        </h4>
                        <p>{$L.l5529}</p>
                        <dl>
                            <dt>{$L.l5530}</dt>
                            <dd>
                                <code>{shown.clientId}</code>
                            </dd>
                            <dt>{$L.l5531}</dt>
                            <dd>
                                <code data-secret-value>{shown.secret}</code>
                                <button type="button" class="vp:btn vp:btn-xs" onclick={() => copy(shown!.secret)}>
                                    <i class="vp:i-[hugeicons--copy-01]" />
                                </button>
                            </dd>
                        </dl>
                        <pre>{curl(shown.clientId, shown.secret)}</pre>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" onclick={() => (shown = null)}>
                            {$L.l5544}
                        </button>
                    </div>
                )}

                {creating && (
                    <form
                        data-integration-form
                        onsubmit={(e: Event) => {
                            e.preventDefault();
                            act(async () => {
                                const r = await api<{ integration: Integration; secret: string }>("/access/integrations", "POST", {
                                    name: form.name,
                                    description: form.description,
                                    roleId: Number(form.roleId),
                                });
                                shown = { clientId: r.integration.clientId, secret: r.secret };
                                creating = false;
                            });
                        }}
                    >
                        <label>
                            <span>{$L.l5524}</span>
                            <input
                                class="vp:input vp:input-sm"
                                required
                                value={form.name}
                                oninput={(e: Event) => (form.name = (e.target as HTMLInputElement).value)}
                            />
                            <small data-agents-pointer data-error={isAiAgent(form.name) ? "" : undefined} role={isAiAgent(form.name) ? "alert" : undefined}>
                                {$L.l12900}{" "}
                                <a href="/access/agents" onclick={(e: Event) => (e.preventDefault(), m.route.set("/access/agents"))}>
                                    {$L.l6800}
                                </a>
                            </small>
                        </label>
                        <label>
                            <span>{$L.l5525}</span>
                            <input class="vp:input vp:input-sm" value={form.description} oninput={(e: Event) => (form.description = (e.target as HTMLInputElement).value)} />
                        </label>
                        <label>
                            <span>{$L.l5526}</span>
                            <select class="vp:select vp:select-sm" required value={form.roleId} onchange={(e: Event) => (form.roleId = (e.target as HTMLSelectElement).value)}>
                                <option value="">—</option>
                                {roles.filter((r) => !isAgentRole(r.name)).map((r) => (
                                    <option value={r.id}>
                                        {r.name} ({r.permissions})
                                    </option>
                                ))}
                            </select>
                        </label>
                        <footer>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (creating = false)}>
                                {$L.l080}
                            </button>
                            <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy || !form.name || !form.roleId || isAiAgent(form.name)}>
                                {$L.l5527}
                            </button>
                        </footer>
                    </form>
                )}

                <table data-am-table>
                    <thead>
                        <tr>
                            <th>{$L.l5524}</th>
                            <th>{$L.l5530}</th>
                            <th>{$L.l5526}</th>
                            <th>{$L.l5542}</th>
                            <th />
                        </tr>
                    </thead>
                    <tbody>
                        {!loaded ? (
                            <tr>
                                <td colspan="5">
                                    <p class="vp:h-6 vp:skeleton" />
                                </td>
                            </tr>
                        ) : !list.length ? (
                            <tr>
                                <td colspan="5" data-empty>
                                    {$L.l5540}
                                </td>
                            </tr>
                        ) : (
                            list.map((i) => [
                                <tr data-integration={i.id} data-off={i.status != "active" ? "true" : undefined} onclick={() => (open = open == i.id ? null : i.id)}>
                                    <td>
                                        <span data-integration-face data-avatar class="vp:mr-2 vp:h-6 vp:w-6 vp:align-middle">
                                            {face(i)}
                                        </span>
                                        <b>{i.name}</b>
                                        {i.status != "active" && <span data-chip-off>{$L.l5545}</span>}
                                        <small>{i.description}</small>
                                    </td>
                                    <td>
                                        <code>{i.clientId}</code>
                                    </td>
                                    <td>{i.role.name}</td>
                                    <td>{fmt(i.lastUsedAt)}</td>
                                    <td>
                                        <i class={open == i.id ? "vp:i-[hugeicons--arrow-up-01]" : "vp:i-[hugeicons--arrow-down-01]"} />
                                    </td>
                                </tr>,
                                open == i.id && (
                                    <tr data-integration-detail>
                                        <td colspan="5">
                                            {canEdit && (
                                                <div class="vp:flex vp:flex-wrap vp:gap-3">
                                                    {(
                                                        [
                                                            ["ownerUserId", "Owner", i.ownerId],
                                                            ["supervisorUserId", "Supervisor", i.supervisorId],
                                                        ] as const
                                                    ).map(([key, label, value]) => (
                                                        <label class="vp:grid vp:gap-1">
                                                            <span>{label}</span>
                                                            <select
                                                                class="vp:select vp:select-sm"
                                                                data-person={key}
                                                                disabled={busy}
                                                                value={value || "0"}
                                                                onchange={(e: Event) => {
                                                                    const id = Number((e.target as HTMLSelectElement).value);
                                                                    act(async () => void (await api(`/access/integrations/${i.id}`, "PATCH", { [key]: id })));
                                                                }}
                                                            >
                                                                <option value="0">Nobody</option>
                                                                {people.map((p) => (
                                                                    <option value={p.id}>{p.name}</option>
                                                                ))}
                                                            </select>
                                                        </label>
                                                    ))}
                                                </div>
                                            )}
                                            <h4>{$L.l5532}</h4>
                                            <ul data-secrets>
                                                {i.secrets.map((s) => (
                                                    <li data-state={s.state}>
                                                        <span>
                                                            <b>{s.label}</b> <code>{s.hint}</code>
                                                        </span>
                                                        <small>
                                                            {s.state == "active"
                                                                ? `${$L.l5541} ${fmt(s.expiresAt)} · ${$L.l5542} ${fmt(s.lastUsedAt)}`
                                                                : s.state}
                                                        </small>
                                                        {canEdit && s.state == "active" && (
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:btn-xs vp:btn-ghost"
                                                                disabled={busy}
                                                                onclick={() => confirm($L.l5539) && act(() => api(`/access/integrations/${i.id}/secrets/${s.id}`, "DELETE"))}
                                                            >
                                                                {$L.l5534}
                                                            </button>
                                                        )}
                                                    </li>
                                                ))}
                                            </ul>
                                            {canEdit && (
                                                <div data-integration-actions>
                                                    <span data-picture-add>
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-sm"
                                                            disabled={busy}
                                                            onclick={(e: Event) => ((e.currentTarget as HTMLElement).nextElementSibling as HTMLInputElement | null)?.click()}
                                                        >
                                                            <i class="vp:i-[hugeicons--image-01]" /> {i.image ? "Change picture" : "Add picture"}
                                                        </button>
                                                        <input
                                                            type="file"
                                                            accept="image/png,image/jpeg"
                                                            class="vp:sr-only"
                                                            tabindex={-1}
                                                            aria-hidden="true"
                                                            disabled={busy}
                                                            onchange={(e: Event) => {
                                                                const input = e.target as HTMLInputElement;
                                                                const file = input.files?.[0];
                                                                input.value = "";
                                                                if (!file) return;
                                                                if (file.size > MAX_PICTURE) {
                                                                    error = "The picture is too large. Use a file of 256 KB or less.";
                                                                    return;
                                                                }
                                                                act(async () => {
                                                                    await api(`/access/integrations/${i.id}/avatar`, "PUT", { image: await readPicture(file) });
                                                                });
                                                            }}
                                                        />
                                                    </span>
                                                    {i.image && (
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-sm vp:btn-ghost"
                                                            data-picture-remove
                                                            disabled={busy}
                                                            onclick={() => act(() => api(`/access/integrations/${i.id}/avatar`, "DELETE"))}
                                                        >
                                                            Remove picture
                                                        </button>
                                                    )}
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-sm"
                                                        disabled={busy}
                                                        onclick={() =>
                                                            act(async () => {
                                                                const r = await api<{ secret: string }>(`/access/integrations/${i.id}/secrets`, "POST", {});
                                                                shown = { clientId: i.clientId, secret: r.secret };
                                                            })
                                                        }
                                                    >
                                                        <i class="vp:i-[hugeicons--key-01]" /> {$L.l5533}
                                                    </button>
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-sm"
                                                        disabled={busy}
                                                        onclick={() =>
                                                            act(() => api(`/access/integrations/${i.id}`, "PATCH", { status: i.status == "active" ? "inactive" : "active" }))
                                                        }
                                                    >
                                                        {i.status == "active" ? $L.l5535 : $L.l5536}
                                                    </button>
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-sm vp:btn-error vp:btn-ghost"
                                                        disabled={busy}
                                                        onclick={() => confirm($L.l5538) && act(() => api(`/access/integrations/${i.id}`, "DELETE").then(() => void (open = null)))}
                                                    >
                                                        {$L.l5537}
                                                    </button>
                                                </div>
                                            )}
                                        </td>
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
