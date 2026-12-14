import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { relativeTime } from "@elements/AccessExpiry";
import { connectionPermissionGroups, productPermissionGroups } from "@elements/ProductGrantDialog";

/**
 * Audit tab for data products (asset, 360) and connections, in two views:
 *  - In ValuePulse: who opened, queried or asked AI about it, allowed or denied, through what (owner, which grant,
 *    open to roles), from where; plus every change to who has access.
 *  - In the source platform: who touched the underlying tables in Databricks (system.access.audit), like
 *    Databricks' own audit log but filtered to this asset.
 */

type Trail = {
    days: number;
    summary: { events: number; people: number; denied: number; changes: number };
    events: Array<{
        at: string;
        user?: { id: string; name: string; email?: string | null } | null;
        action: string;
        allowed: boolean;
        via?: string | null;
        grantName?: string | null;
        detail?: string | null;
        ip?: string | null;
        client?: string | null;
    }>;
};
type Source = {
    available: boolean;
    platform?: string | null;
    connection?: string | null;
    scope: Array<string>;
    reason?: string | null;
    days: number;
    events: Array<{
        at: string;
        who?: string | null;
        service?: string | null;
        action?: string | null;
        target?: string | null;
        ip?: string | null;
        client?: string | null;
        status?: string | null;
        /** identity_metadata.run_by_display_name / run_as_display_name / acting_resource_display_name */
        whoName?: string | null;
        runAs?: string | null;
        actingResource?: string | null;
        errorMessage?: string | null;
        requestId?: string | null;
        sessionId?: string | null;
        eventId?: string | null;
        workspaceId?: string | null;
        auditLevel?: string | null;
        /** request_params as JSON */
        params?: string | null;
    }>;
};

const changeLabels: Record<string, string> = {
    "grant.create": "Granted access",
    "grant.update": "Changed access",
    "grant.revoke": "Revoked access",
    "grant.expire": "Shortened access",
    "request.create": "Requested access",
    "request.withdraw": "Withdrew request",
    "request.approve": "Approved request",
    "request.reject": "Rejected request",
};

/** Databricks audit actions in plain words. */
const sourceLabels: Record<string, string> = {
    getTable: "Opened table",
    generateTemporaryTableCredential: "Read data",
    updateTables: "Changed table",
    createTable: "Created table",
    deleteTable: "Dropped table",
    getEffectivePermissions: "Checked permissions",
    updatePermissions: "Changed permissions",
    metadataAndPermissionsSnapshot: "Synced metadata",
    listEntityTagAssignments: "Read tags",
    listPolicies: "Read policies",
    tableExists: "Checked table exists",
    getSchema: "Opened schema",
    getCatalog: "Opened catalog",
    listTables: "Listed tables",
    commandSubmit: "Ran query",
    getTableEntityLineages: "Viewed lineage",
    getFrequentQueryByTable: "Viewed usage",
    getFrequentlyJoinedTables: "Viewed usage",
    getFrequentUserByTable: "Viewed usage",
    getPopularEntities: "Viewed usage",
    getPopularColumns: "Viewed usage",
};

const humanize = (s?: string | null) =>
    (s ?? "").replace(/([a-z])([A-Z])/g, "$1 $2").replace(/^./, (c) => c.toUpperCase());

const exact = (iso: string) => {
    const d = new Date(iso);
    return Number.isNaN(d.getTime()) ? iso : d.toLocaleString();
};

const shortTime = (iso: string) => {
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return iso;
    const sameDay = d.toDateString() == new Date().toDateString();
    return sameDay
        ? d.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" })
        : d.toLocaleDateString(undefined, { month: "short", day: "numeric" }) +
              ", " +
              d.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" });
};

/** A bare id as the user is a Databricks service principal (e.g. ValuePulse's own token). */
const isServicePrincipal = (who?: string | null) => !!who && /^[0-9a-f]{8}-[0-9a-f]{4}-/.test(who);

export const AuditTrail: m.ClosureComponent<{ kind: "product" | "connection"; id: string | number }> = ({ attrs }) => {
    let view: "app" | "source" = "app",
        days = 30,
        filter: "all" | "allowed" | "denied" | "changes" = "all",
        trail: Trail | null = null,
        source: Source | null = null,
        loadingTrail = true,
        loadingSource = false,
        error = "",
        /** source view: everyone | people | service principals */
        whoFilter: "all" | "people" | "principals" = "all",
        openRow: string | null = null;
    const groups = attrs.kind == "connection" ? connectionPermissionGroups : productPermissionGroups;
    const actionLabel = (a: string) =>
        changeLabels[a] ??
        groups.flatMap((g) => g.permissions).find((p) => p.key == a)?.label ??
        humanize(a.replace(/^(product|connection)/, ""));

    const loadTrail = () => {
        loadingTrail = true;
        $U.http
            .query<Trail>({
                url: $V.api.endpoints.audit.trail,
                method: "GET",
                params: { kind: attrs.kind, id: attrs.id, days },
                background: true,
            })
            .then((r: any) => ((trail = (r?.data ?? r) as Trail), (error = "")))
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(() => ((loadingTrail = false), m.redraw()));
    };
    const loadSource = () => {
        loadingSource = true;
        $U.http
            .query<Source>({
                url: $V.api.endpoints.audit.source,
                method: "GET",
                params: { kind: attrs.kind, id: attrs.id, days },
                background: true,
            })
            .then((r: any) => (source = (r?.data ?? r) as Source))
            .catch(
                (e: any) =>
                    (source = {
                        available: false,
                        reason: e?.response?.message || $L.l104,
                        scope: [],
                        days,
                        events: [],
                    }),
            )
            .finally(() => ((loadingSource = false), m.redraw()));
    };
    loadTrail();

    const viaText = (e: Trail["events"][number]) =>
        e.via == "owner"
            ? "Owner"
            : e.via == "grant"
              ? `Grant: ${e.grantName ?? "—"}`
              : e.via == "open"
                ? "Open to roles"
                : e.via == "not-granted"
                  ? "No grant"
                  : e.via == "no-role-permission"
                    ? "Role lacks permission"
                    : (e.detail ?? "");

    return {
        view: () => {
            const events = (trail?.events ?? []).filter((e) =>
                filter == "all"
                    ? true
                    : filter == "changes"
                      ? e.via == "change"
                      : filter == "denied"
                        ? !e.allowed
                        : e.allowed && e.via != "change",
            );
            return (
                <div class="AuditTrail">
                    <div data-audit-toolbar>
                        <div data-views role="tablist">
                            <button
                                type="button"
                                role="tab"
                                aria-selected={String(view == "app")}
                                onclick={() => (view = "app")}
                            >
                                <i class="vp:i-[hugeicons--shield-user]" />
                                {$L.l995}
                            </button>
                            <button
                                type="button"
                                role="tab"
                                aria-selected={String(view == "source")}
                                onclick={() => {
                                    view = "source";
                                    source || loadingSource || loadSource();
                                }}
                            >
                                <i class="vp:i-[hugeicons--database-02]" />
                                {source?.platform ? $L.l996.replace("%platform%", humanize(source.platform)) : $L.l997}
                            </button>
                        </div>
                        <select
                            class="vp:select vp:select-sm"
                            aria-label={$L.l998}
                            value={String(days)}
                            onchange={(e: Event) => {
                                days = Number((e.target as HTMLSelectElement).value);
                                loadTrail();
                                source = null;
                                view == "source" && loadSource();
                            }}
                        >
                            {[7, 30, 90].map((d) => (
                                <option value={String(d)}>{$L.l999.replace("%n%", String(d))}</option>
                            ))}
                        </select>
                    </div>

                    {view == "app" ? (
                        loadingTrail && !trail ? (
                            <div class="vp:h-40 vp:w-full vp:skeleton" />
                        ) : error && !trail ? (
                            <p data-audit-empty>{error}</p>
                        ) : (
                            <>
                                <div data-audit-stats>
                                    {[
                                        { k: "all", n: trail!.summary.events, l: $L.l1000 },
                                        { k: "people", n: trail!.summary.people, l: $L.l1001 },
                                        { k: "denied", n: trail!.summary.denied, l: $L.l1002 },
                                        { k: "changes", n: trail!.summary.changes, l: $L.l1003 },
                                    ].map((s) => (
                                        <button
                                            type="button"
                                            data-stat={s.k}
                                            aria-pressed={String(filter == s.k)}
                                            disabled={s.k == "people"}
                                            onclick={() => (filter = filter == s.k ? "all" : (s.k as any))}
                                        >
                                            <b>{s.n.toLocaleString()}</b>
                                            <small>{s.l}</small>
                                        </button>
                                    ))}
                                </div>
                                {!events.length ? (
                                    <p data-audit-empty>{trail!.events.length ? $L.l992 : $L.l1004}</p>
                                ) : (
                                    <div data-audit-table>
                                        <table class="vp:table vp:table-sm">
                                            <thead>
                                                <tr>
                                                    <th>{$L.l1005}</th>
                                                    <th>{$L.l1006}</th>
                                                    <th>{$L.l1007}</th>
                                                    <th>{$L.l1008}</th>
                                                    <th>{$L.l1009}</th>
                                                    <th>{$L.l1010}</th>
                                                </tr>
                                            </thead>
                                            <tbody>
                                                {events.map((e) => (
                                                    <tr
                                                        data-denied={e.allowed ? undefined : ""}
                                                        data-change={e.via == "change" ? "" : undefined}
                                                    >
                                                        <td title={exact(e.at)}>{shortTime(e.at)}</td>
                                                        <td>
                                                            <b>{e.user?.name ?? "—"}</b>
                                                            {e.user?.email && <small>{e.user.email}</small>}
                                                        </td>
                                                        <td>{actionLabel(e.action)}</td>
                                                        <td>
                                                            <span
                                                                data-result={
                                                                    e.via == "change"
                                                                        ? "change"
                                                                        : e.allowed
                                                                          ? "allowed"
                                                                          : "denied"
                                                                }
                                                            >
                                                                {e.via == "change"
                                                                    ? $L.l1011
                                                                    : e.allowed
                                                                      ? $L.l1012
                                                                      : $L.l1013}
                                                            </span>
                                                        </td>
                                                        <td data-how title={e.detail ?? undefined}>
                                                            {viaText(e)}
                                                        </td>
                                                        <td>
                                                            <small>
                                                                {[e.ip, e.client].filter(Boolean).join(" · ") || "—"}
                                                            </small>
                                                        </td>
                                                    </tr>
                                                ))}
                                            </tbody>
                                        </table>
                                    </div>
                                )}
                                <small data-audit-note>{$L.l1014}</small>
                            </>
                        )
                    ) : loadingSource && !source ? (
                        <div class="vp:h-40 vp:w-full vp:skeleton" />
                    ) : !source?.available ? (
                        <p data-audit-empty>{source?.reason ?? $L.l104}</p>
                    ) : (
                        <>
                            <div data-audit-scope>
                                <small>{$L.l1015.replace("%connection%", source.connection ?? "")}</small>
                                {source.scope.slice(0, 6).map((t) => (
                                    <code>{t}</code>
                                ))}
                                {source.scope.length > 6 && <small>+{source.scope.length - 6}</small>}
                            </div>
                            <div data-views data-who-filter role="tablist" aria-label={$L.l1006}>
                                {(
                                    [
                                        ["all", $L.l1019],
                                        ["people", $L.l1020],
                                        ["principals", $L.l1021],
                                    ] as const
                                ).map(([k, label]) => (
                                    <button
                                        type="button"
                                        role="tab"
                                        aria-selected={String(whoFilter == k)}
                                        onclick={() => (whoFilter = k)}
                                    >
                                        {label}
                                    </button>
                                ))}
                            </div>
                            {!source.events.length ? (
                                <p data-audit-empty>{$L.l1004}</p>
                            ) : (
                                <div data-audit-table>
                                    <table class="vp:table vp:table-sm">
                                        <thead>
                                            <tr>
                                                <th>{$L.l1005}</th>
                                                <th>{$L.l1006}</th>
                                                <th>{$L.l1007}</th>
                                                <th>{$L.l1016}</th>
                                                <th>{$L.l1010}</th>
                                                <th>{$L.l1008}</th>
                                            </tr>
                                        </thead>
                                        <tbody>
                                            {source.events
                                                .filter((e) =>
                                                    whoFilter == "all"
                                                        ? true
                                                        : whoFilter == "principals"
                                                          ? isServicePrincipal(e.who)
                                                          : !isServicePrincipal(e.who),
                                                )
                                                .map((e, i) => {
                                                    const ok = !e.status || e.status.startsWith("2"),
                                                        sp = isServicePrincipal(e.who),
                                                        id = e.eventId || `${e.at}:${i}`,
                                                        open = openRow == id,
                                                        params = (() => {
                                                            try {
                                                                return Object.entries(
                                                                    JSON.parse(e.params || "{}") as Record<
                                                                        string,
                                                                        string
                                                                    >,
                                                                );
                                                            } catch {
                                                                return [] as Array<[string, string]>;
                                                            }
                                                        })();
                                                    return [
                                                        <tr
                                                            data-denied={ok ? undefined : ""}
                                                            data-open={open ? "" : undefined}
                                                            data-expandable
                                                            onclick={() => (openRow = open ? null : id)}
                                                        >
                                                            <td title={exact(e.at)}>
                                                                <i
                                                                    class={
                                                                        open
                                                                            ? "vp:i-[hugeicons--arrow-down-01]"
                                                                            : "vp:i-[hugeicons--arrow-right-01]"
                                                                    }
                                                                />
                                                                {shortTime(e.at)}
                                                            </td>
                                                            <td>
                                                                <b>{e.whoName || (sp ? $L.l1017 : e.who) || "—"}</b>
                                                                <small>
                                                                    {sp
                                                                        ? $L.l1017
                                                                        : e.who && e.who != e.whoName
                                                                          ? e.who
                                                                          : ""}
                                                                </small>
                                                                {e.runAs && e.runAs != e.whoName && (
                                                                    <small>{$L.l1022.replace("%who%", e.runAs)}</small>
                                                                )}
                                                                {e.actingResource && (
                                                                    <small>
                                                                        {$L.l1023.replace("%app%", e.actingResource)}
                                                                    </small>
                                                                )}
                                                            </td>
                                                            <td title={`${e.service}/${e.action}`}>
                                                                {sourceLabels[e.action ?? ""] ?? humanize(e.action)}
                                                            </td>
                                                            <td>
                                                                <code>{e.target ?? "—"}</code>
                                                            </td>
                                                            <td>
                                                                <small>
                                                                    {[e.ip, e.client].filter(Boolean).join(" · ") ||
                                                                        "—"}
                                                                </small>
                                                            </td>
                                                            <td>
                                                                <span data-result={ok ? "allowed" : "denied"}>
                                                                    {ok ? "OK" : e.status}
                                                                </span>
                                                                {!ok && e.errorMessage && (
                                                                    <small data-error>{e.errorMessage}</small>
                                                                )}
                                                            </td>
                                                        </tr>,
                                                        open && (
                                                            <tr data-details>
                                                                <td colspan={6}>
                                                                    <dl>
                                                                        <dt>{$L.l1024}</dt>
                                                                        <dd>
                                                                            <code>
                                                                                {e.service} / {e.action}
                                                                            </code>
                                                                        </dd>
                                                                        {e.who && (
                                                                            <>
                                                                                <dt>{$L.l1025}</dt>
                                                                                <dd>
                                                                                    <code>{e.who}</code>
                                                                                </dd>
                                                                            </>
                                                                        )}
                                                                        {(
                                                                            [
                                                                                [$L.l1026, e.requestId],
                                                                                [$L.l1027, e.sessionId],
                                                                                [$L.l1028, e.eventId],
                                                                                [$L.l1029, e.workspaceId],
                                                                                [$L.l1030, e.auditLevel],
                                                                            ] as Array<
                                                                                [string, string | null | undefined]
                                                                            >
                                                                        )
                                                                            .filter(([, v]) => v)
                                                                            .map(([k, v]) => (
                                                                                <>
                                                                                    <dt>{k}</dt>
                                                                                    <dd>
                                                                                        <code>{v}</code>
                                                                                    </dd>
                                                                                </>
                                                                            ))}
                                                                    </dl>
                                                                    {!!params.length && (
                                                                        <>
                                                                            <b data-params-title>{$L.l1031}</b>
                                                                            <dl>
                                                                                {params.map(([k, v]) => (
                                                                                    <>
                                                                                        <dt>{k}</dt>
                                                                                        <dd>
                                                                                            <code>{String(v)}</code>
                                                                                        </dd>
                                                                                    </>
                                                                                ))}
                                                                            </dl>
                                                                        </>
                                                                    )}
                                                                    <small data-audit-note>{$L.l1032}</small>
                                                                </td>
                                                            </tr>
                                                        ),
                                                    ];
                                                })}
                                        </tbody>
                                    </table>
                                </div>
                            )}
                            <small data-audit-note>
                                {$L.l1018
                                    .replace("%n%", String(source.events.length))
                                    .replace("%when%", relativeTime(source.events.at(-1)?.at))}
                            </small>
                        </>
                    )}
                </div>
            );
        },
    };
};
