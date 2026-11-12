import m from "mithril";
import { $L } from "@core/locales";

/**
 * Time-bound access for data products (asset and 360) and connections.
 * Mirrors the backend policy (TimeBoundAccessPolicy, AccessPolicy:{DataProducts,Connections}) so the form can
 * guide people; the backend is the one that enforces it.
 */
export type AccessKind = "product" | "connection";

export const accessPolicies: Record<
    AccessKind,
    { defaultReadDays: number; maxReadDays: number; defaultElevatedDays: number; maxElevatedDays: number }
> = {
    product: { defaultReadDays: 30, maxReadDays: 90, defaultElevatedDays: 7, maxElevatedDays: 14 },
    // connections hold credentials and reach the whole source system: elevated access is shorter
    connection: { defaultReadDays: 30, maxReadDays: 90, defaultElevatedDays: 3, maxElevatedDays: 7 },
};

/** Data product policy (kept for existing callers). */
export const accessPolicy = accessPolicies.product;

/** Permission keys that only let someone look at or ask about a data product. */
export const readOnlyProductKeys = new Set([
    "productsList",
    "productDetailsRead",
    "productInsightsRead",
    "productSemanticsRead",
    "productAuditRead",
    "productAIChat",
    "productQuery",
    "productLineageRead",
    "productOntologyRead",
    "productGlossaryRead",
    "productRequest",
]);

/** Permission keys that only let someone look at, browse or query through a connection. */
export const readOnlyConnectionKeys = new Set([
    "connectionsList",
    "connectionDetailsRead",
    "connectionRepositoryRead",
    "connectionAuditRead",
    "connectionLineageRead",
    "connectionQuery",
    "connectionAIChat",
]);

export const isElevated = (keys: Iterable<string>, kind: AccessKind = "product") => {
    const readOnly = kind == "connection" ? readOnlyConnectionKeys : readOnlyProductKeys;
    return [...keys].some((k) => !readOnly.has(k));
};

const DAY = 86_400_000;

/** "in 5 days", "3 days ago", "today", "Never". */
export const relativeTime = (value?: VPTypeApp.DateTime | string | null, never = $L.l858) => {
    if (!value) return never;
    const t = new Date(value as any).getTime();
    if (Number.isNaN(t)) return never;
    const days = Math.round((t - Date.now()) / DAY);
    const rtf = new Intl.RelativeTimeFormat(undefined, { numeric: "auto" });
    if (Math.abs(days) >= 365) return rtf.format(Math.round(days / 365), "year");
    if (Math.abs(days) >= 60) return rtf.format(Math.round(days / 30), "month");
    return rtf.format(days, "day");
};

export type ExpiryTone = "permanent" | "standing" | "expired" | "soon" | "ok";

export const expiryInfo = (
    expiry?: VPTypeApp.DateTime | string | null,
    steward = false,
): { tone: ExpiryTone; label: string } => {
    // Owners and custodians may keep standing access: show it, but not as a risk.
    if (!expiry) return { tone: steward ? "standing" : "permanent", label: $L.l859 };
    const t = new Date(expiry as any).getTime();
    if (t <= Date.now()) return { tone: "expired", label: $L.l860 };
    return { tone: t - Date.now() <= 7 * DAY ? "soon" : "ok", label: $L.l861.replace("%when%", relativeTime(expiry)) };
};

/** Expiry pill: red when permanent, amber when soon/expired, neutral otherwise. */
/** Expiry pill: red when permanent for non-owners, amber when soon/expired, neutral otherwise. */
export const AccessExpiryBadge: m.Component<{ expiry?: VPTypeApp.DateTime | string | null; steward?: boolean }> = {
    view: ({ attrs: { expiry, steward } }) => {
        const info = expiryInfo(expiry, steward);
        return (
            <span data-expiry={info.tone} title={expiry ? new Date(expiry as any).toLocaleString() : undefined}>
                {info.label}
            </span>
        );
    },
};

const isoDate = (d: Date) => d.toISOString().slice(0, 10);

/**
 * Duration picker for a data-product grant: preset durations within policy plus a custom date.
 * Writes payload.expiry as YYYY-MM-DD. Elevated permissions get the shorter limits.
 */
export const AccessDurationPicker: m.Component<{
    payload: { expiry: any };
    keys: Iterable<string>;
    kind?: AccessKind;
}> = {
    view: ({ attrs: { payload, keys, kind = "product" } }) => {
        const policy = accessPolicies[kind],
            elevated = isElevated(keys, kind),
            max = elevated ? policy.maxElevatedDays : policy.maxReadDays,
            fallback = elevated ? policy.defaultElevatedDays : policy.defaultReadDays,
            presets = [...new Set([1, 3, 7, 14, 30, 90].filter((d) => d <= max && (d != 3 || max <= 7)))],
            today = new Date(),
            current = payload.expiry ? String(payload.expiry).slice(0, 10) : null,
            daysFor = (d: number) => isoDate(new Date(today.getTime() + d * DAY)),
            selected = presets.find((d) => daysFor(d) == current);
        // Always land on a valid, time-bound value.
        if (!current || current > daysFor(max)) payload.expiry = daysFor(fallback);
        return (
            <div data-access-duration>
                <div class="vp:flex vp:justify-between vp:gap-4">
                    <span>{$L.l862}</span>
                    <small data-access-level={elevated ? "elevated" : "read"}>{elevated ? $L.l863 : $L.l864}</small>
                </div>
                <div data-presets role="radiogroup" aria-label={$L.l862}>
                    {presets.map((d) => (
                        <button
                            type="button"
                            role="radio"
                            aria-checked={String(selected == d)}
                            onclick={() => (payload.expiry = daysFor(d))}
                        >
                            {d == 1 ? $L.l865 : $L.l866.replace("%n%", String(d))}
                        </button>
                    ))}
                    <input
                        type="date"
                        class="vp:input vp:input-sm"
                        aria-label={$L.l179}
                        min={daysFor(1)}
                        max={daysFor(max)}
                        value={payload.expiry ? String(payload.expiry).slice(0, 10) : ""}
                        onchange={(e: Event) =>
                            (payload.expiry = (e.target as HTMLInputElement).value || daysFor(fallback))
                        }
                    />
                </div>
                <small data-hint>
                    {(elevated ? (kind == "connection" ? $L.l955 : $L.l867) : $L.l868).replace("%max%", String(max))} {$L.l869}
                </small>
            </div>
        );
    },
};
