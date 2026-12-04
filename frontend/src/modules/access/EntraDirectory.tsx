import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

/**
 * Automatic identity management for Microsoft Entra ID and Google Workspace: each directory's connection (Sign-in
 * security → Directory), and live search of their people and groups for the pickers (merged with local people,
 * marked "from Entra" / "from Google"). Picking a directory person who has no account creates it just in time.
 */

export type DirectorySource = "entra" | "google";

export type DirectoryStatus = {
    configured: boolean;
    status: "connected" | "pending" | "error" | "disconnected";
    tenantId?: string;
    /** Google Workspace */
    customerId?: string;
    domain?: string;
    adminEmail?: string;
    connectedAt?: string;
    connectedBy?: string;
    lastSyncAt?: string;
    lastSyncTrigger?: string;
    lastSync?: {
        added: number;
        removed: number;
        deactivated: number;
        reactivated: number;
        keptForSafety: number;
        notSignedUp: number;
        groups: number;
    };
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
    source: DirectorySource;
};
export type EntraGroupHit = {
    id: string;
    name: string;
    description?: string;
    mail?: string;
    source: DirectorySource;
    linkedTo: Array<{ key: string; name: string }>;
};

const base = (source: DirectorySource) => (source == "google" ? "/access/google-directory" : "/access/directory");

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;
const when = (s?: string) =>
    s
        ? new Date(s).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" })
        : $L.l5910;

let connected: Promise<Record<DirectorySource, boolean>> | null = null;
const statusOf = (source: DirectorySource) =>
    api<DirectoryStatus>(base(source))
        .then((s) => s.status == "connected")
        .catch(() => false);

/** Both directories (Microsoft Entra and Google Workspace), searched together; each result says where it came from. */
export const entra = {
    /** Which directories are connected (asked once per page load). */
    sources: (): Promise<Record<DirectorySource, boolean>> =>
        (connected ??= Promise.all([statusOf("entra"), statusOf("google")]).then(([e, g]) => ({
            entra: e,
            google: g,
        }))),
    /** Whether the company has any connected directory the signed-in person may search. */
    connected: (): Promise<boolean> => entra.sources().then((s) => s.entra || s.google),
    reset: () => (connected = null),
    searchUsers: async (q: string) => {
        const s = await entra.sources();
        const runs = (["entra", "google"] as const)
            .filter((x) => s[x])
            .map((x) =>
                api<Array<EntraPerson>>(`${base(x)}/users?q=${encodeURIComponent(q)}`)
                    .then((r) => (Array.isArray(r) ? r.map((p) => ({ ...p, source: x })) : []))
                    .catch(() => [] as Array<EntraPerson>),
            );
        return (await Promise.all(runs)).flat();
    },
    searchGroups: async (q: string) => {
        const s = await entra.sources();
        const runs = await Promise.allSettled(
            (["entra", "google"] as const)
                .filter((x) => s[x])
                .map((x) =>
                    api<Array<EntraGroupHit>>(`${base(x)}/groups?q=${encodeURIComponent(q)}`).then((r) =>
                        (Array.isArray(r) ? r : []).map((g) => ({ ...g, source: x })),
                    ),
                ),
        );
        const ok = runs
            .filter((r) => r.status == "fulfilled")
            .flatMap((r) => (r as PromiseFulfilledResult<Array<EntraGroupHit>>).value);
        const failed = runs.find((r) => r.status == "rejected") as PromiseRejectedResult | undefined;
        if (!ok.length && failed) throw failed.reason;
        return ok;
    },
    /** The person's ValuePulse account (created now if they have none). */
    resolve: (id: string, source: DirectorySource = "entra") =>
        api<{ id: string; name: string; email: string; status: string; created: boolean }>(
            `${base(source)}/users/${id}/resolve`,
            "POST",
            {},
        ),
    /** Team ↔ group link endpoints of a directory */
    teamLinks: (teamKey: string, source: DirectorySource = "entra") =>
        `/access/teams/${teamKey}/${source == "google" ? "google" : "entra"}-groups`,
};

export const directoryIcon = (source?: DirectorySource | null) =>
    source == "google" ? "vp:i-[logos--google-icon]" : "vp:i-[logos--microsoft-icon]";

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
                        .catch(
                            (e: any) => mine == seq && ((s.results = []), (s.error = e?.response?.message || $L.l104)),
                        )
                        .finally(() => mine == seq && ((s.loading = false), m.redraw())),
                wait,
            );
        },
    };
    return s;
};

/** Small "from Entra" / "from Google" chip */
export const EntraChip: m.Component<{ label?: string; source?: DirectorySource | null }> = {
    view: ({ attrs }) => (
        <em data-entra-chip data-source={attrs.source ?? "entra"}>
            <i class={directoryIcon(attrs.source)} /> {attrs.label ?? (attrs.source == "google" ? $L.l5981 : $L.l5923)}
        </em>
    ),
};

/** The wording of each directory's card */
const TEXT = {
    entra: {
        title: () => $L.l5900,
        explain: () => $L.l5901,
        connect: () => $L.l5902,
        how: () => $L.l5903,
        done: () => $L.l5916,
        off: () => $L.l5917,
        leave: () => $L.l5915,
        cadence: () => $L.l5919,
        param: "directory",
    },
    google: {
        title: () => $L.l5969,
        explain: () => $L.l5970,
        connect: () => $L.l5971,
        how: () => $L.l5972,
        done: () => $L.l5973,
        off: () => $L.l5974,
        leave: () => $L.l5975,
        cadence: () => $L.l5976,
        param: "googleDirectory",
    },
};

/** Access management → Sign-in security → Directory: connect / disconnect, status, last sync, Sync now (Entra or Google). */
export const DirectoryCard: m.ClosureComponent<{ source?: DirectorySource }> = ({ attrs: first }) => {
    const source: DirectorySource = first.source ?? "entra",
        url = base(source),
        T = TEXT[source];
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
    run(() => api<DirectoryStatus>(url));
    // back from Microsoft's admin consent page / Google's sign-in
    const back = m.route.param(T.param) as string | undefined;
    if (back == "connected") $U.toast.open({ type: "success", message: T.done() });
    else if (back == "error") error = (m.route.param("message") as string) || $L.l104;
    const connect = async () => {
        busy = true;
        error = "";
        try {
            const root = String($V.api.endpoints.root ?? "");
            const res = await api<{ url: string }>(`${url}/connect`, "POST", {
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
        <span data-dir-chip={s}>
            {s == "connected" ? $L.l5904 : s == "pending" ? $L.l5905 : s == "error" ? $L.l5939 : $L.l5906}
        </span>
    );
    return {
        view: () =>
            !data ? (
                <p class="vp:h-24 vp:skeleton" />
            ) : (
                <section data-org-signin data-directory={source}>
                    <h3>
                        <i class={directoryIcon(source)} /> {T.title()} {chip(data.status)}
                    </h3>
                    <p data-explain>{T.explain()}</p>
                    {error && <p data-error>{error}</p>}
                    {data.status == "connected" ? (
                        <div data-dir-grid>
                            <dl>
                                {source == "google" ? (
                                    <>
                                        <div>
                                            <dt>{$L.l5977}</dt>
                                            <dd>
                                                <code>{data.domain}</code>
                                            </dd>
                                        </div>
                                        <div>
                                            <dt>{$L.l5978}</dt>
                                            <dd>{data.adminEmail}</dd>
                                        </div>
                                    </>
                                ) : (
                                    <div>
                                        <dt>{$L.l5912}</dt>
                                        <dd>
                                            <code>{data.tenantId}</code>
                                        </dd>
                                    </div>
                                )}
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
                                                {data.lastSync.keptForSafety > 0 &&
                                                    ` · ${$L.l5940.replace("%n%", String(data.lastSync.keptForSafety))}`}
                                            </small>
                                        )}
                                    </dd>
                                </div>
                            </dl>
                            {data.lastError && <p data-error>{data.lastError}</p>}
                            <small data-hint>{T.cadence()}</small>
                            {data.canEdit && (
                                <div data-dir-actions>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-sm"
                                        disabled={busy}
                                        onclick={() => run(() => api<DirectoryStatus>(`${url}/sync`, "POST", {}))}
                                    >
                                        {busy ? (
                                            <i class="vp:i-[hugeicons--loading-03] vp:animate-spin" />
                                        ) : (
                                            <i class="vp:i-[hugeicons--refresh]" />
                                        )}{" "}
                                        {$L.l5908}
                                    </button>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-sm"
                                        disabled={busy}
                                        onclick={() =>
                                            confirm(T.leave()) &&
                                            run(() => api<DirectoryStatus>(`${url}/disconnect`, "POST", {}))
                                        }
                                    >
                                        {$L.l5907}
                                    </button>
                                </div>
                            )}
                        </div>
                    ) : (
                        <div data-dir-connect>
                            {data.lastError && <p data-error>{data.lastError}</p>}
                            <small data-hint>{T.how()}</small>
                            {data.canEdit &&
                                (data.configured ? (
                                    <button type="button" class="vp:btn vp:btn-sm" disabled={busy} onclick={connect}>
                                        <i class={directoryIcon(source)} /> {T.connect()}
                                    </button>
                                ) : (
                                    <small data-hint>{T.off()}</small>
                                ))}
                        </div>
                    )}
                </section>
            ),
    };
};
