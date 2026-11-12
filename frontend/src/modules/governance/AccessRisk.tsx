import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";
import { AccessExpiryBadge, relativeTime } from "@elements/AccessExpiry";

/**
 * Access risk for data products (asset and 360): standing access that should be time-bound, access nobody
 * uses, elevated access held by non-owners, and access about to lapse — with one-click fixes.
 */

type RiskKey = "permanent" | "unused" | "elevated" | "expiring" | "expired";

type Card = {
    key: RiskKey;
    label: string;
    hint: string;
    count: number;
    series?: Array<number> | null;
    change?: number | null;
};
type Suggestion = {
    key: string;
    title: string;
    detail: string;
    action: "expire" | "revoke" | "review";
    days?: number | null;
    grantIds: Array<string>;
};
type Row = {
    grantId: string;
    grantName: string;
    identity: { kind: "user" | "role" | "department"; id: string; name: string; detail?: string | null };
    /** kind: product | connection; kit: asset | 360 for products, the platform for connections */
    resource: { kind: "product" | "connection"; id: string; name: string; kit: string };
    access: "read" | "elevated";
    permissions: Array<string>;
    expiry?: string | null;
    firstGranted: string;
    lastUsed?: string | null;
    steward: boolean;
    risks: Array<RiskKey>;
};
type Policy = {
    defaultReadDays: number;
    maxReadDays: number;
    defaultElevatedDays: number;
    maxElevatedDays: number;
    unusedAfterDays: number;
};
type Summary = {
    generated: string;
    policy: Policy;
    policies?: Partial<Record<"product" | "connection", Policy>>;
    cards: Array<Card>;
    suggestions: Array<Suggestion>;
    grants: Array<Row>;
};

const cardIcons: Record<string, string> = {
    permanent: "vp:i-[hugeicons--infinity-01]",
    unused: "vp:i-[hugeicons--sleeping]",
    elevated: "vp:i-[hugeicons--security-lock]",
    expiring: "vp:i-[hugeicons--clock-01]",
};
const riskIcons: Record<RiskKey, string> = {
    permanent: "vp:i-[hugeicons--infinity-01]",
    unused: "vp:i-[hugeicons--sleeping]",
    elevated: "vp:i-[hugeicons--security-lock]",
    expiring: "vp:i-[hugeicons--clock-01]",
    expired: "vp:i-[hugeicons--cancel-circle]",
};
const riskLabels: Record<RiskKey, string> = {
    permanent: $L.l859,
    unused: $L.l893,
    elevated: $L.l894,
    expiring: $L.l895,
    expired: $L.l860,
};

const initials = (name: string) =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]?.toUpperCase())
        .join("") || "?";

/** Area sparkline; flat line when there's no history. */
const Sparkline: m.Component<{ series?: Array<number> | null }> = {
    view: ({ attrs: { series } }) => {
        const values = series?.length ? series : [0, 0];
        const w = 160,
            h = 40,
            max = Math.max(1, ...values),
            step = w / Math.max(1, values.length - 1),
            pts = values.map((v, i) => `${(i * step).toFixed(1)},${(h - 2 - (v / max) * (h - 6)).toFixed(1)}`);
        return (
            <svg data-spark viewBox={`0 0 ${w} ${h}`} preserveAspectRatio="none" aria-hidden="true">
                <polygon points={`0,${h} ${pts.join(" ")} ${w},${h}`} />
                <polyline points={pts.join(" ")} />
            </svg>
        );
    },
};

export const AccessRisk: m.ClosureComponent = () => {
    let data: Summary | null = null,
        error = "",
        loading = true,
        filter: RiskKey | "all" = "all",
        resourceFilter: "all" | "product" | "connection" = "all",
        search = "",
        busy = false,
        confirmRevoke: string | null = null;
    const selected = new Set<string>();

    const load = () => {
        loading = true;
        return $U.http
            .query<Summary>({ url: $V.api.endpoints.accessRisk.summary, method: "GET", background: true })
            .then((res: any) => {
                data = (res?.data ?? res) as Summary;
                error = "";
            })
            .catch((e) => (error = e?.response?.message || $L.l104))
            .finally(() => {
                loading = false;
                m.redraw();
            });
    };

    const bulk = (action: "expire" | "revoke", grantIds: Array<string>, days?: number | null) => {
        if (!grantIds.length) return;
        busy = true;
        return $U.http
            .query<{ done: number; failed: Array<{ id: string; reason: string }> }>({
                url: $V.api.endpoints.accessRisk.bulk,
                method: "POST",
                body: { action, days, grantIds },
                background: true,
            })
            .then((res: any) => {
                const r = res?.data ?? res;
                if (r?.done) $U.toast.open({ type: "success", message: $L.l883.replace("%done%", String(r.done)) });
                if (r?.failed?.length)
                    $U.toast.open({
                        type: "error",
                        message: $L.l884
                            .replace("%n%", String(r.failed.length))
                            .replace("%reason%", r.failed[0].reason),
                    });
                selected.clear();
                confirmRevoke = null;
                return load();
            })
            .catch((e) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(() => {
                busy = false;
                m.redraw();
            });
    };

    load();

    return {
        view: () => {
            if (loading && !data) return <div class="AccessRisk">{m(SkeletonTable, { border: true })}</div>;
            if (error && !data)
                return <div class="AccessRisk">{m(NoData, { title: $L.l854, description: error })}</div>;
            const d = data!,
                q = search.trim().toLowerCase(),
                rows = d.grants.filter(
                    (r) =>
                        (filter == "all" || r.risks.includes(filter)) &&
                        (resourceFilter == "all" || r.resource.kind == resourceFilter) &&
                        (!q ||
                            `${r.identity.name} ${r.identity.detail ?? ""} ${r.resource.name} ${r.resource.kit}`
                                .toLowerCase()
                                .includes(q)),
                ),
                selectedIds = [...selected],
                allChecked = rows.length > 0 && rows.every((r) => selected.has(r.grantId));
            return (
                <div class="AccessRisk" data-busy={busy ? "" : undefined}>
                    {/* Header */}
                    <header data-risk-header>
                        <div>
                            <h2>
                                <i class={$A.icons.ui.shieldDT} />
                                {$L.l854}
                            </h2>
                            <p>{$L.l855}</p>
                        </div>
                        <div data-policies>
                            {(["product", "connection"] as const).map((k) => {
                                const p = d.policies?.[k] ?? (k == "product" ? d.policy : null);
                                return (
                                    p && (
                                        <span data-policy>
                                            <i
                                                class={
                                                    k == "product"
                                                        ? "vp:i-[hugeicons--package]"
                                                        : "vp:i-[hugeicons--database-02]"
                                                }
                                            />
                                            <b>{k == "product" ? $L.l951 : $L.l952}</b>
                                            {$L.l885
                                                .replace("%r%", String(p.maxReadDays))
                                                .replace("%e%", String(p.maxElevatedDays))}
                                        </span>
                                    )
                                );
                            })}
                        </div>
                    </header>

                    {/* Risk cards */}
                    <section data-risk-cards>
                        {d.cards.map((c) => (
                            <button
                                type="button"
                                data-card={c.key}
                                aria-pressed={String(filter == c.key)}
                                onclick={() => (filter = filter == c.key ? "all" : c.key)}
                            >
                                <span data-card-label>
                                    <i class={cardIcons[c.key]} />
                                    {c.label}
                                </span>
                                <span data-card-value>
                                    <b>{c.count.toLocaleString()}</b>
                                    <small>{$L.l856}</small>
                                    {c.change != null && (
                                        <em
                                            data-change={c.change > 0 ? "up" : c.change < 0 ? "down" : "flat"}
                                            title={$L.l891}
                                        >
                                            {c.change > 0 ? "+" : ""}
                                            {c.change}%
                                        </em>
                                    )}
                                </span>
                                <small data-card-hint>{c.hint}</small>
                                {m(Sparkline, { series: c.series })}
                            </button>
                        ))}
                    </section>

                    {/* Suggestions */}
                    {!!d.suggestions.length && (
                        <section data-risk-suggestions>
                            <h3>{$L.l857}</h3>
                            <div>
                                {d.suggestions.map((s) => (
                                    <article data-suggestion={s.action}>
                                        <i
                                            class={
                                                s.action == "revoke"
                                                    ? "vp:i-[hugeicons--user-remove-01]"
                                                    : s.action == "expire"
                                                      ? "vp:i-[hugeicons--timer-02]"
                                                      : "vp:i-[hugeicons--view]"
                                            }
                                        />
                                        <div>
                                            <b>{s.title}</b>
                                            <small>{s.detail}</small>
                                        </div>
                                        {s.action == "review" ? (
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-xs"
                                                onclick={() => (filter = "expiring")}
                                            >
                                                {$L.l892}
                                            </button>
                                        ) : s.action == "expire" ? (
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-primary vp:btn-xs"
                                                disabled={busy}
                                                onclick={() => bulk("expire", s.grantIds, s.days)}
                                            >
                                                {$L.l877.replace("%n%", String(s.days))}
                                            </button>
                                        ) : (
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-soft vp:btn-error vp:btn-xs"
                                                disabled={busy}
                                                onclick={() =>
                                                    confirmRevoke == s.key
                                                        ? bulk("revoke", s.grantIds)
                                                        : (confirmRevoke = s.key)
                                                }
                                            >
                                                {confirmRevoke == s.key ? $L.l879 : $L.l878}
                                            </button>
                                        )}
                                    </article>
                                ))}
                            </div>
                        </section>
                    )}

                    {/* Grants */}
                    <section data-risk-grants>
                        <div data-grants-toolbar>
                            <h3>
                                {rows.length.toLocaleString()} {$L.l889}
                            </h3>
                            <div data-filters role="tablist">
                                {(["all", "permanent", "unused", "elevated", "expiring", "expired"] as const).map(
                                    (f) => (
                                        <button
                                            type="button"
                                            role="tab"
                                            aria-selected={String(filter == f)}
                                            onclick={() => (filter = f)}
                                        >
                                            {f == "all" ? $L.l880 : riskLabels[f]}
                                        </button>
                                    ),
                                )}
                            </div>
                            <div data-filters data-resource-filter role="tablist" aria-label={$L.l950}>
                                {(["all", "product", "connection"] as const).map((k) => (
                                    <button
                                        type="button"
                                        role="tab"
                                        aria-selected={String(resourceFilter == k)}
                                        onclick={() => (resourceFilter = k)}
                                    >
                                        {k == "all" ? $L.l953 : k == "product" ? $L.l951 : $L.l952}
                                    </button>
                                ))}
                            </div>
                            <label class="vp:input vp:input-sm" data-search>
                                <i class={$A.icons.ui.searchLens} />
                                <input
                                    type="search"
                                    placeholder={$L.l888}
                                    value={search}
                                    oninput={(e: InputEvent) => (search = (e.target as HTMLInputElement).value)}
                                />
                            </label>
                        </div>

                        {!!selectedIds.length && (
                            <div data-bulkbar>
                                <b>{$L.l881.replace("%n%", String(selectedIds.length))}</b>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-xs"
                                    disabled={busy}
                                    onclick={() => bulk("expire", selectedIds, 7)}
                                >
                                    {$L.l877.replace("%n%", "7")}
                                </button>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-xs"
                                    disabled={busy}
                                    onclick={() => bulk("expire", selectedIds, 30)}
                                >
                                    {$L.l877.replace("%n%", "30")}
                                </button>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-soft vp:btn-error vp:btn-xs"
                                    disabled={busy}
                                    onclick={() =>
                                        confirmRevoke == "bulk" ? bulk("revoke", selectedIds) : (confirmRevoke = "bulk")
                                    }
                                >
                                    {confirmRevoke == "bulk" ? $L.l879 : $L.l878}
                                </button>
                            </div>
                        )}

                        {!d.grants.length ? (
                            m(NoData, { title: $L.l854, description: $L.l882, mini: true })
                        ) : (
                            <div data-table-wrap>
                                <table class="vp:table vp:table-sm">
                                    <thead>
                                        <tr>
                                            <th>
                                                <input
                                                    type="checkbox"
                                                    class="vp:checkbox vp:checkbox-xs"
                                                    aria-label={$L.l880}
                                                    checked={allChecked}
                                                    onchange={() =>
                                                        allChecked
                                                            ? rows.forEach((r) => selected.delete(r.grantId))
                                                            : rows.forEach((r) => selected.add(r.grantId))
                                                    }
                                                />
                                            </th>
                                            <th>{$L.l872}</th>
                                            <th>{$L.l950}</th>
                                            <th>{$L.l870}</th>
                                            <th>{$L.l874}</th>
                                            <th>{$L.l875}</th>
                                            <th>{$L.l871}</th>
                                            <th>{$L.l876}</th>
                                            <th />
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {rows.map((r) => (
                                            <tr
                                                key={`${r.grantId}:${r.identity.kind}:${r.identity.id}`}
                                                data-selected={selected.has(r.grantId) ? "" : undefined}
                                            >
                                                <td>
                                                    <input
                                                        type="checkbox"
                                                        class="vp:checkbox vp:checkbox-xs"
                                                        aria-label={r.identity.name}
                                                        checked={selected.has(r.grantId)}
                                                        onchange={() =>
                                                            selected.has(r.grantId)
                                                                ? selected.delete(r.grantId)
                                                                : selected.add(r.grantId)
                                                        }
                                                    />
                                                </td>
                                                <td>
                                                    <div data-identity={r.identity.kind}>
                                                        <span data-avatar>
                                                            {r.identity.kind == "user" ? (
                                                                initials(r.identity.name)
                                                            ) : (
                                                                <i
                                                                    class={
                                                                        r.identity.kind == "role"
                                                                            ? "vp:i-[hugeicons--user-group]"
                                                                            : "vp:i-[hugeicons--building-03]"
                                                                    }
                                                                />
                                                            )}
                                                        </span>
                                                        <div>
                                                            <b>{r.identity.name}</b>
                                                            <small>{r.steward ? $L.l890 : r.identity.detail}</small>
                                                        </div>
                                                    </div>
                                                </td>
                                                <td>
                                                    <div data-product data-resource={r.resource.kind}>
                                                        <span data-kit={r.resource.kit}>
                                                            {r.resource.kind == "connection"
                                                                ? r.resource.kit || $L.l954
                                                                : r.resource.kit == "360"
                                                                  ? $L.l887
                                                                  : $L.l886}
                                                        </span>
                                                        <b title={r.resource.name}>{r.resource.name}</b>
                                                    </div>
                                                </td>
                                                <td>
                                                    <span data-access-level={r.access} title={r.permissions.join(", ")}>
                                                        {r.access == "elevated" ? $L.l863 : $L.l864}
                                                    </span>
                                                </td>
                                                <td>
                                                    {m(AccessExpiryBadge, { expiry: r.expiry, steward: r.steward })}
                                                </td>
                                                <td>
                                                    <span title={new Date(r.firstGranted).toLocaleString()}>
                                                        {relativeTime(r.firstGranted)}
                                                    </span>
                                                </td>
                                                <td>
                                                    <span data-muted={r.lastUsed ? undefined : ""}>
                                                        {relativeTime(r.lastUsed)}
                                                    </span>
                                                </td>
                                                <td>
                                                    <span data-risks>
                                                        {r.risks.map((k) =>
                                                            m(FloatingPopper, {
                                                                options: { mode: "tooltip" },
                                                                anchor: (
                                                                    <i
                                                                        data-risk={k}
                                                                        class={riskIcons[k]}
                                                                        aria-label={riskLabels[k]}
                                                                    />
                                                                ),
                                                                content: riskLabels[k],
                                                            }),
                                                        )}
                                                    </span>
                                                </td>
                                                <td>
                                                    <div data-row-actions>
                                                        {!r.steward &&
                                                            !r.risks.includes("expired") &&
                                                            (r.expiry == null || r.risks.includes("elevated")) && (
                                                                <button
                                                                    type="button"
                                                                    class="vp:btn vp:btn-xs"
                                                                    disabled={busy}
                                                                    onclick={() => bulk("expire", [r.grantId], 7)}
                                                                >
                                                                    {$L.l877.replace("%n%", "7")}
                                                                </button>
                                                            )}
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                                                            disabled={busy}
                                                            aria-label={confirmRevoke == r.grantId ? $L.l879 : $L.l878}
                                                            title={confirmRevoke == r.grantId ? $L.l879 : $L.l878}
                                                            onclick={() =>
                                                                confirmRevoke == r.grantId
                                                                    ? bulk("revoke", [r.grantId])
                                                                    : (confirmRevoke = r.grantId)
                                                            }
                                                        >
                                                            <i
                                                                class={
                                                                    confirmRevoke == r.grantId
                                                                        ? "vp:i-[hugeicons--alert-02] vp:text-error"
                                                                        : $A.icons.ui.delete
                                                                }
                                                            />
                                                        </button>
                                                    </div>
                                                </td>
                                            </tr>
                                        ))}
                                    </tbody>
                                </table>
                            </div>
                        )}
                    </section>
                </div>
            );
        },
    };
};
