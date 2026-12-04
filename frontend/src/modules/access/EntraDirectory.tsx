import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

/**
 * Automatic identity management for Microsoft Entra ID: the company's directory connection (Sign-in security →
 * Directory), and live search of Entra people and groups for the pickers (merged with local people, marked
 * "from Entra"). Picking an Entra person who has no account creates it just in time (active, New member).
 */

export type DirectoryStatus = {
    configured: boolean;
    status: "connected" | "pending" | "error" | "disconnected";
    tenantId?: string;
    connectedAt?: string;
    connectedBy?: string;
    lastSyncAt?: string;
    lastSyncTrigger?: string;
    lastSync?: { added: number; removed: number; deactivated: number; reactivated: number; keptForSafety: number; notSignedUp: number; groups: number };
    lastError?: string;
    deactivated: number;
    linkedTeams: number;
    linkedGroups: number;
    managedMembers: number;
    canEdit: boolean;
    permissions: Array<string>;
};
export type EntraPerson = {
    id: string;
    name: string;
    email?: string;
    upn?: string;
    jobTitle?: string;
    guest?: boolean;
    /** their ValuePulse account, when they have one */
    userId?: string | null;
    source: "entra";
};
export type EntraGroupHit = {
    id: string;
    name: string;
    description?: string;
    mail?: string;
    linkedTo: Array<{ key: string; name: string }>;
};

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;
const when = (s?: string) =>
    s ? new Date(s).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" }) : $L.l5910;

let connected: Promise<boolean> | null = null;

export const entra = {
    /** Whether the company has a connected directory the signed-in person may search (asked once per page load). */
    connected: (): Promise<boolean> =>
        (connected ??= api<DirectoryStatus>("/access/directory")
            .then((s) => s.status == "connected")
            .catch(() => false)),
    reset: () => (connected = null),
    searchUsers: (q: string) => api<Array<EntraPerson>>(`/access/directory/users?q=${encodeURIComponent(q)}`).catch(() => [] as Array<EntraPerson>),
    searchGroups: (q: string) => api<Array<EntraGroupHit>>(`/access/directory/groups?q=${encodeURIComponent(q)}`),
    /** The person's ValuePulse account (created now if they have none). */
    resolve: (oid: string) =>
        api<{ id: string; name: string; email: string; status: string; created: boolean }>(`/access/directory/users/${oid}/resolve`, "POST", {}),
};

/** Debounced live search: call `run(q)` on every keystroke, read `results` / `loading` in the view. */
export const liveSearch = <T,>(fn: (q: string) => Promise<Array<T>>, wait = 300) => {
    let timer: any,
        seq = 0;
    const s = {
        q: "",
        results: [] as Array<T>,
        loading: false,
        error: "",
        run: (q: string) => {
            s.q = q.trim();
            clearTimeout(timer);
            if (s.q.length < 2) {
                s.results = [];
                s.loading = false;
                return;
            }
            s.loading = true;
            const mine = ++seq;
            timer = setTimeout(
                () =>
                    fn(s.q)
                        .then((r) => mine == seq && ((s.results = Array.isArray(r) ? r : []), (s.error = "")))
                        .catch((e: any) => mine == seq && ((s.results = []), (s.error = e?.response?.message || $L.l104)))
                        .finally(() => mine == seq && ((s.loading = false), m.redraw())),
                wait,
            );
        },
    };
    return s;
};

/** Small "from Entra" chip */
export const EntraChip: m.Component<{ label?: string }> = {
    view: ({ attrs }) => (
        <em data-entra-chip>
            <i class="vp:i-[logos--microsoft-icon]" /> {attrs.label ?? $L.l5923}
        </em>
    ),
};

/** Access management → Sign-in security → Directory: connect / disconnect, status, last sync, Sync now. */
export const DirectoryCard: m.ClosureComponent = () => {
    let data: DirectoryStatus | null = null,
        busy = false,
        error = "";
    const run = async (fn: () => Promise<DirectoryStatus>) => {
        busy = true;
        error = "";
        try {
            data = await fn();
            entra.reset();
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        } finally {
            busy = false;
            m.redraw();
        }
    };
    run(() => api<DirectoryStatus>("/access/directory"));
    // back from Microsoft's admin consent page
    const back = m.route.param("directory") as string | undefined;
    if (back == "connected") $U.toast.open({ type: "success", message: $L.l5916 });
    else if (back == "error") error = (m.route.param("message") as string) || $L.l104;
    const connect = async () => {
        busy = true;
        error = "";
        try {
            const root = String($V.api.endpoints.root ?? "");
            const res = await api<{ url: string }>("/access/directory/connect", "POST", {
                redirectBase: /^https?:\/\//.test(root) ? root : `${location.origin}${root}`,
                returnPath: "/access/security",
            });
            window.location.href = res.url;
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
            busy = false;
            m.redraw();
        }
    };
    const chip = (s: DirectoryStatus["status"]) => (
        <span data-dir-chip={s}>{s == "connected" ? $L.l5904 : s == "pending" ? $L.l5905 : s == "error" ? $L.l5939 : $L.l5906}</span>
    );
    return {
        view: () =>
            !data ? (
                <p class="vp:h-24 vp:skeleton" />
            ) : (
                <section data-org-signin data-directory>
                    <h3>
                        {$L.l5900} {chip(data.status)}
                    </h3>
                    <p data-explain>{$L.l5901}</p>
                    {error && <p data-error>{error}</p>}
                    {data.status == "connected" ? (
                        <div data-dir-grid>
                            <dl>
                                <div>
                                    <dt>{$L.l5912}</dt>
                                    <dd>
                                        <code>{data.tenantId}</code>
                                    </dd>
                                </div>
                                <div>
                                    <dt>{$L.l5918}</dt>
                                    <dd>
                                        {data.linkedTeams} · {data.linkedGroups} {$L.l5913.toLowerCase()}
                                    </dd>
                                </div>
                                <div>
                                    <dt>{$L.l5914}</dt>
                                    <dd>{data.managedMembers}</dd>
                                </div>
                                <div>
                                    <dt>{$L.l5909}</dt>
                                    <dd>
                                        {when(data.lastSyncAt)}
                                        {data.lastSync && (
                                            <small>
                                                {$L.l5911
                                                    .replace("%a%", String(data.lastSync.added))
                                                    .replace("%r%", String(data.lastSync.removed))
                                                    .replace("%d%", String(data.lastSync.deactivated))}
                                                {data.lastSync.keptForSafety > 0 && ` · ${$L.l5940.replace("%n%", String(data.lastSync.keptForSafety))}`}
                                            </small>
                                        )}
                                    </dd>
                                </div>
                            </dl>
                            {data.lastError && <p data-error>{data.lastError}</p>}
                            <small data-hint>{$L.l5919}</small>
                            {data.canEdit && (
                                <div data-dir-actions>
                                    <button type="button" class="vp:btn vp:btn-sm" disabled={busy} onclick={() => run(() => api<DirectoryStatus>("/access/directory/sync", "POST", {}))}>
                                        {busy ? <i class="vp:i-[hugeicons--loading-03] vp:animate-spin" /> : <i class="vp:i-[hugeicons--refresh]" />} {$L.l5908}
                                    </button>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-sm vp:btn-ghost"
                                        disabled={busy}
                                        onclick={() => confirm($L.l5915) && run(() => api<DirectoryStatus>("/access/directory/disconnect", "POST", {}))}
                                    >
                                        {$L.l5907}
                                    </button>
                                </div>
                            )}
                        </div>
                    ) : (
                        <div data-dir-connect>
                            {data.lastError && <p data-error>{data.lastError}</p>}
                            <small data-hint>{$L.l5903}</small>
                            {data.canEdit &&
                                (data.configured ? (
                                    <button type="button" class="vp:btn vp:btn-sm" disabled={busy} onclick={connect}>
                                        <i class="vp:i-[logos--microsoft-icon]" /> {$L.l5902}
                                    </button>
                                ) : (
                                    <small data-hint>{$L.l5917}</small>
                                ))}
                        </div>
                    )}
                </section>
            ),
    };
};
