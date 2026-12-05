import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { DialogControls } from "@elements/DialogControls";
import { AccessDurationPicker, accessPolicies, isElevated, type AccessKind } from "@elements/AccessExpiry";
import { entra, liveSearch, EntraChip, type EntraPerson } from "@modules/access/EntraDirectory";

/**
 * Grant access to a data product (asset or 360) or a connection (Databricks, Snowflake...), designed around three questions:
 * WHO (one search across people and roles), WHAT (access levels instead of 23 raw
 * permissions; grouped, explained permissions when customizing) and HOW LONG (time-bound by policy),
 * with a live plain-language preview of exactly what will be granted.
 */

/** "department" only appears on older grants; new grants are to people or roles. */
type PrincipalKind = "user" | "role" | "department";
type Principal = {
    from: PrincipalKind;
    entity: { id: any; name: string; email?: string; image?: string; [k: string]: any };
};
type Candidate = Principal & { search: string; detail?: string };
/** A company-defined access level (saved permission bundle), from /governance/access-levels. */
type CompanyLevel = {
    id: string;
    name: string;
    description?: string | null;
    permissions: Array<string>;
    access: "read" | "elevated";
    createdBy?: string | null;
};

/** Plain-language catalog of data product permissions, grouped by what people do. */
export const productPermissionGroups: Array<{
    key: string;
    label: string;
    icon: string;
    permissions: Array<{ key: string; label: string; detail: string; danger?: boolean }>;
}> = [
    {
        key: "discover",
        label: "Discover",
        icon: "vp:i-[hugeicons--view]",
        permissions: [
            { key: "productDetailsRead", label: "View details", detail: "Overview, owners, SLA and status" },
            { key: "productInsightsRead", label: "View insights", detail: "Usage, quality and KPIs" },
            { key: "productSemanticsRead", label: "View semantics", detail: "Business definitions and metrics" },
            { key: "productLineageRead", label: "View lineage", detail: "Where the data comes from and goes" },
            { key: "productOntologyRead", label: "View ontology", detail: "Entities, relationships and graph" },
            { key: "productGlossaryRead", label: "View glossary", detail: "Business terms and meanings" },
            { key: "productAuditRead", label: "View audit log", detail: "Who changed what, and when" },
        ],
    },
    {
        key: "use",
        label: "Use the data",
        icon: "vp:i-[hugeicons--ai-chat-02]",
        permissions: [
            { key: "productAIChat", label: "Ask AI", detail: "Chat with the product and its data" },
            { key: "productQuery", label: "Query data", detail: "Run queries and see row-level data" },
            { key: "productRequest", label: "Request more access", detail: "Ask the owners for additional access" },
        ],
    },
    {
        key: "curate",
        label: "Curate",
        icon: "vp:i-[hugeicons--edit-02]",
        permissions: [
            { key: "productUpdate", label: "Edit product", detail: "Change name, description, owners and assets" },
            { key: "productGlossaryUpdate", label: "Edit glossary", detail: "Add and change business terms" },
            { key: "productGlossaryGenerate", label: "Generate glossary with AI", detail: "Draft terms from the data" },
            {
                key: "productFormGenerate",
                label: "Generate descriptions with AI",
                detail: "Draft product documentation",
            },
            { key: "productDraft", label: "Move to draft", detail: "Take the product back to draft" },
        ],
    },
    {
        key: "govern",
        label: "Govern",
        icon: "vp:i-[hugeicons--checkmark-badge-01]",
        permissions: [
            { key: "productCertify", label: "Certify", detail: "Mark the product as trusted" },
            { key: "productArchive", label: "Archive", detail: "Retire the product" },
            { key: "productDelete", label: "Delete product", detail: "Permanently remove it", danger: true },
        ],
    },
    {
        key: "share",
        label: "Manage access",
        icon: "vp:i-[hugeicons--user-lock-01]",
        permissions: [
            { key: "productPermissionsList", label: "See who has access", detail: "View grants on this product" },
            { key: "productPermissionCreate", label: "Grant access", detail: "Give others access" },
            { key: "productPermissionUpdate", label: "Change access", detail: "Edit existing grants" },
            { key: "productPermissionDelete", label: "Revoke access", detail: "Remove others' access" },
        ],
    },
];

const viewer = [
    "productDetailsRead",
    "productInsightsRead",
    "productSemanticsRead",
    "productLineageRead",
    "productOntologyRead",
    "productGlossaryRead",
];
const analyst = [...viewer, "productAIChat", "productQuery", "productRequest", "productAuditRead"];
const editor = [
    ...analyst,
    "productUpdate",
    "productGlossaryUpdate",
    "productGlossaryGenerate",
    "productFormGenerate",
    "productDraft",
];
const steward = [
    ...editor,
    "productCertify",
    "productArchive",
    "productPermissionsList",
    "productPermissionCreate",
    "productPermissionUpdate",
    "productPermissionDelete",
];

/** Access levels people actually think in. Delete is never part of a level: it must be chosen explicitly. */
export const productAccessLevels = [
    {
        key: "viewer",
        label: "Viewer",
        icon: "vp:i-[hugeicons--view]",
        detail: "Browse details, insights, semantics, lineage, ontology and glossary.",
        keys: viewer,
    },
    {
        key: "analyst",
        label: "Analyst",
        icon: "vp:i-[hugeicons--ai-chat-02]",
        detail: "Everything a viewer can, plus ask AI and query the data.",
        keys: analyst,
    },
    {
        key: "editor",
        label: "Editor",
        icon: "vp:i-[hugeicons--edit-02]",
        detail: "Analyst, plus edit the product and curate its glossary.",
        keys: editor,
    },
    {
        key: "steward",
        label: "Steward",
        icon: "vp:i-[hugeicons--checkmark-badge-01]",
        detail: "Editor, plus certify, archive and manage who has access.",
        keys: steward,
    },
] as const;

/** Plain-language catalog of connection permissions (Databricks, Snowflake, Postgres... sources). */
export const connectionPermissionGroups: typeof productPermissionGroups = [
    {
        key: "explore",
        label: "Explore",
        icon: "vp:i-[hugeicons--database-02]",
        permissions: [
            { key: "connectionDetailsRead", label: "View details", detail: "Platform, settings and status" },
            {
                key: "connectionRepositoryRead",
                label: "Browse catalog",
                detail: "Databases, schemas, tables and columns",
            },
            { key: "connectionLineageRead", label: "View lineage", detail: "How tables feed each other" },
            { key: "connectionAuditRead", label: "View audit log", detail: "Who changed what, and when" },
        ],
    },
    {
        key: "use",
        label: "Use the data",
        icon: "vp:i-[hugeicons--ai-chat-02]",
        permissions: [
            { key: "connectionQuery", label: "Query data", detail: "Run queries against the source system" },
            { key: "connectionAIChat", label: "Ask AI", detail: "Chat with the source's data" },
        ],
    },
    {
        key: "maintain",
        label: "Maintain",
        icon: "vp:i-[hugeicons--settings-02]",
        permissions: [
            { key: "connectionUpdate", label: "Edit connection", detail: "Change settings and credentials" },
            {
                key: "connectionDelete",
                label: "Delete connection",
                detail: "Remove it and everything built on it",
                danger: true,
            },
        ],
    },
    {
        key: "share",
        label: "Manage access",
        icon: "vp:i-[hugeicons--user-lock-01]",
        permissions: [
            { key: "connectionPermissionsList", label: "See who has access", detail: "View grants on this connection" },
            { key: "connectionPermissionCreate", label: "Grant access", detail: "Give others access" },
            { key: "connectionPermissionUpdate", label: "Change access", detail: "Edit existing grants" },
            { key: "connectionPermissionDelete", label: "Revoke access", detail: "Remove others' access" },
        ],
    },
];

const cBrowser = ["connectionDetailsRead", "connectionRepositoryRead", "connectionLineageRead"];
const cAnalyst = [...cBrowser, "connectionQuery", "connectionAIChat", "connectionAuditRead"];
const cMaintainer = [...cAnalyst, "connectionUpdate"];
const cAdmin = [
    ...cMaintainer,
    "connectionPermissionsList",
    "connectionPermissionCreate",
    "connectionPermissionUpdate",
    "connectionPermissionDelete",
];

/** Connection access levels. Delete is never part of a level. */
export const connectionAccessLevels = [
    {
        key: "browser",
        label: "Browser",
        icon: "vp:i-[hugeicons--database-02]",
        detail: "See the connection and browse its catalog and lineage.",
        keys: cBrowser,
    },
    {
        key: "analyst",
        label: "Analyst",
        icon: "vp:i-[hugeicons--ai-chat-02]",
        detail: "Browser, plus query the source and ask AI.",
        keys: cAnalyst,
    },
    {
        key: "maintainer",
        label: "Maintainer",
        icon: "vp:i-[hugeicons--settings-02]",
        detail: "Analyst, plus change settings and credentials.",
        keys: cMaintainer,
    },
    {
        key: "admin",
        label: "Admin",
        icon: "vp:i-[hugeicons--user-lock-01]",
        detail: "Maintainer, plus manage who has access.",
        keys: cAdmin,
    },
] as const;

/** What changes between resource kinds; the dialog itself is shared. */
export type GrantConfig = {
    kind: AccessKind;
    groups: typeof productPermissionGroups;
    levels: ReadonlyArray<{ key: string; label: string; icon: string; detail: string; keys: ReadonlyArray<string> }>;
    defaultLevel: string;
    deleteKey: string;
    canManageLevels: () => boolean;
    elevatedWarning: string;
    deleteWarning: string;
};

export const productGrantConfig: GrantConfig = {
    kind: "product",
    groups: productPermissionGroups,
    levels: productAccessLevels,
    defaultLevel: "analyst",
    deleteKey: "productDelete",
    canManageLevels: () =>
        $U.auth.can($A.permissions.productPermissionCreate, $A.scopes.products) &&
        $U.auth.can($A.permissions.productPermissionUpdate, $A.scopes.products),
    elevatedWarning: "Elevated access lets them change, certify or share this product. It can last at most %max% days.",
    deleteWarning: "Includes permanently deleting this product.",
};

export const connectionGrantConfig: GrantConfig = {
    kind: "connection",
    groups: connectionPermissionGroups,
    levels: connectionAccessLevels,
    defaultLevel: "browser",
    deleteKey: "connectionDelete",
    canManageLevels: () =>
        $U.auth.can($A.permissions.connectionPermissionCreate, $A.scopes.connections) &&
        $U.auth.can($A.permissions.connectionPermissionUpdate, $A.scopes.connections),
    elevatedWarning:
        "Elevated access lets them change this connection's settings and credentials or share it. It can last at most %max% days.",
    deleteWarning: "Includes deleting this connection and what's built on it.",
};

const sameKeys = (a: Iterable<string>, b: Iterable<string>) => {
    const x = new Set(a),
        y = new Set(b);
    return x.size == y.size && [...x].every((k) => y.has(k));
};

const initials = (name = "") =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]?.toUpperCase())
        .join("") || "?";

const kindIcon: Record<PrincipalKind, string> = {
    user: "",
    role: "vp:i-[hugeicons--user-group]",
    department: "vp:i-[hugeicons--building-03]",
};

const longDate = (iso?: string | null) =>
    iso
        ? new Date(`${String(iso).slice(0, 10)}T12:00:00`).toLocaleDateString(undefined, {
              month: "short",
              day: "numeric",
              year: "numeric",
          })
        : "";

interface ProductGrantDialog extends VPTypeApp.DialogAttributes {
    /** Resource kind configuration; data products by default. */
    config?: GrantConfig;
    state: VPTypeApp.ArchetypeState<VPTypeAuth.Grant, true>;
    source: { id: any; name?: string; owner?: { id: any }; custodians?: Array<{ id: any }>; [k: string]: any };
    entity?: VPTypeAuth.Grant;
    callback?: () => void;
}

export const ProductGrantDialog: m.ClosureComponent<ProductGrantDialog> = ({ attrs }) => {
    const { state, entity, source, callback } = attrs,
        config = attrs.config ?? productGrantConfig,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        stewards = new Set(
            [source?.owner?.id, ...(source?.custodians ?? []).map((c) => c?.id)].filter((x) => x != null).map(String),
        ),
        payload = {
            name: entity?.name ?? "",
            note: entity?.note ?? "",
            status: (entity?.status as any) ?? "active",
            expiry: entity?.expiry ? String(entity.expiry).slice(0, 10) : (null as string | null),
            principals: (entity?.principals ?? []).map((p: any) => ({
                from: p.from,
                entity: p.entity,
            })) as Array<Principal>,
            keys: new Set<string>((entity?.permissions ?? []).map((p: any) => p.key)),
        };
    let level: string =
            config.levels.find((l) => sameKeys(l.keys, payload.keys))?.key ?? (entity ? "custom" : config.defaultLevel),
        query = "",
        pickerOpen = false,
        candidates: Array<Candidate> = [],
        loadingCandidates = true,
        nameTouched = !!entity?.name,
        saving = false,
        error = "",
        companyLevels: Array<CompanyLevel> = [],
        newLevel = { open: false, name: "", description: "", busy: false, error: "" },
        confirmDeleteLevel: string | null = null;
    const canManageLevels = config.canManageLevels();
    // people from the company's connected Entra directory, searched live (their account is created when picked)
    let directory = false;
    const fromEntra = liveSearch<EntraPerson>((q) => entra.searchUsers(q));
    if ($U.auth.can($A.permissions.usersList, $A.scopes.users)) entra.connected().then((c) => ((directory = c), m.redraw()));
    const pickEntra = (e: EntraPerson) =>
        (e.userId ? Promise.resolve({ id: e.userId, name: e.name }) : entra.resolve(e.id, e.source))
            .then((u) => {
                if (!payload.principals.some((p) => p.from == "user" && String(p.entity.id) == String(u.id)))
                    payload.principals.push({ from: "user", entity: { id: u.id, name: u.name } as any });
                query = "";
                pickerOpen = false;
            })
            .catch((err: any) => (error = err?.response?.message || $L.l104))
            .finally(m.redraw);
    if (level != "custom") payload.keys = new Set(config.levels.find((l) => l.key == level)!.keys);

    dialog._screen.size = "large";

    // WHO: people and roles in one searchable list.
    const get = (url: string, params: Record<string, any> = {}) =>
        $U.http
            .query({ url, method: "GET", params: { limit: 500, ...params }, background: true })
            .then((r: any) => r?.data ?? r)
            .catch(() => null);
    get($V.api.endpoints.accessLevels.collection, { kind: config.kind }).then((list) => {
        companyLevels = Array.isArray(list) ? list : [];
        if (level == "custom") {
            const match = companyLevels.find((l) => sameKeys(l.permissions, payload.keys));
            if (match) level = `co:${match.id}`;
        }
        m.redraw();
    });
    Promise.all([
        $U.auth.can($A.permissions.usersList, $A.scopes.users) ? get($V.api.endpoints.users.collection) : null,
        $U.auth.can($A.permissions.rolesList, $A.scopes.roles) ? get($V.api.endpoints.roles.collection) : null,
    ]).then(([users, roles]) => {
        const list: Array<Candidate> = [];
        (Array.isArray(users) ? users : []).forEach((u: any) =>
            list.push({ from: "user", entity: u, detail: u.email, search: `${u.name} ${u.email ?? ""}`.toLowerCase() }),
        );
        (Array.isArray(roles) ? roles : []).forEach((r: any) =>
            list.push({ from: "role", entity: r, detail: $L.l902, search: `${r.name} role`.toLowerCase() }),
        );
        // People and roles only: department membership doesn't grant access to products yet.
        candidates = list;
        loadingCandidates = false;
        m.redraw();
    });

    /** Placeholder names only the kinds that are actually available (e.g. no "roles" without access to roles). */
    const searchHint = () => {
        const kinds = (["user", "role"] as const).filter((k) => candidates.some((c) => c.from == k));
        const words = { user: $L.l945, role: $L.l946 };
        if (!kinds.length) return $L.l913;
        const list = kinds.map((k) => words[k]);
        return $L.l948.replace(
            "%what%",
            list.length == 1 ? list[0] : `${list.slice(0, -1).join(", ")} ${$L.l949} ${list.at(-1)}`,
        );
    };
    const isPicked = (c: { from: string; entity: { id: any } }) =>
        payload.principals.some((p) => p.from == c.from && String(p.entity.id) == String(c.entity.id));
    const isSteward = (p: Principal) => p.from == "user" && stewards.has(String(p.entity.id));
    const levelDef = () =>
        config.levels.find((l) => l.key == level) ??
        (() => {
            const c = companyLevels.find((l) => `co:${l.id}` == level);
            return c ? { key: level, label: c.name } : undefined;
        })();

    /** Saves the current custom selection as a reusable, company-wide access level. */
    const saveLevel = () => {
        if (newLevel.busy || !newLevel.name.trim()) return;
        newLevel.busy = true;
        newLevel.error = "";
        $U.http
            .query<CompanyLevel>({
                url: $V.api.endpoints.accessLevels.collection,
                method: "POST",
                params: { kind: config.kind },
                body: {
                    name: newLevel.name.trim(),
                    description: newLevel.description.trim(),
                    permissions: [...payload.keys],
                },
                background: true,
            })
            .then((res: any) => {
                const created = (res?.data ?? res) as CompanyLevel;
                companyLevels = [...companyLevels, created].sort((a, b) => a.name.localeCompare(b.name));
                level = `co:${created.id}`;
                newLevel.open = false;
                newLevel.name = newLevel.description = "";
                $U.toast.open({ type: "success", message: $L.l935.replace("%name%", created.name) });
            })
            .catch((e: any) => (newLevel.error = e?.response?.message || $L.l104))
            .finally(() => {
                newLevel.busy = false;
                m.redraw();
            });
    };

    const deleteLevel = (c: CompanyLevel) => {
        if (confirmDeleteLevel != c.id) return (confirmDeleteLevel = c.id);
        $U.http
            .query({
                url: $V.api.endpoints.accessLevels.document,
                method: "DELETE",
                params: { level: c.id, kind: config.kind },
                background: true,
            })
            .then(() => {
                companyLevels = companyLevels.filter((l) => l.id != c.id);
                if (level == `co:${c.id}`) level = "custom"; // keep the same permissions, now as a custom selection
                $U.toast.open({ type: "success", message: $L.l936.replace("%name%", c.name) });
            })
            .catch((e: any) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(() => {
                confirmDeleteLevel = null;
                m.redraw();
            });
    };
    const autoName = () => {
        const who =
            payload.principals
                .map((p) => p.entity.name)
                .slice(0, 2)
                .join(", ") + (payload.principals.length > 2 ? ` +${payload.principals.length - 2}` : "");
        return [levelDef()?.label ?? $L.l904, who].filter(Boolean).join(" · ");
    };
    const missing = () =>
        !payload.principals.length
            ? $L.l905
            : !payload.keys.size
              ? $L.l906
              : !(nameTouched ? payload.name : autoName()).trim()
                ? $L.l907
                : "";

    const save = () => {
        if (missing() || saving) return;
        saving = true;
        error = "";
        $U.http
            .query({
                method: entity ? "PUT" : "POST",
                url: entity ? `${state.path}/${entity.id}` : state.path,
                params: { id: source?.id },
                body: {
                    name: (nameTouched ? payload.name : autoName()).trim(),
                    note: payload.note,
                    status: payload.status,
                    expiry: payload.expiry,
                    permissions: [...payload.keys],
                    principals: payload.principals.map(({ from, entity }) => ({ from, entity: String(entity.id) })),
                },
                background: true,
            })
            .then(() => {
                $U.toast.open({ type: "success", message: $L.l908.replace("%name%", source?.name ?? "") });
                $U.dialog.close(attrs);
                callback?.();
            })
            .catch((e: any) => (error = e?.response?.message || e?.response || $L.l104))
            .finally(() => {
                saving = false;
                m.redraw();
            });
    };

    return {
        view: () => {
            const q = query.trim().toLowerCase(),
                results = candidates.filter((c) => !isPicked(c) && (!q || c.search.includes(q))).slice(0, 8),
                entraResults = directory && q.length >= 2
                    ? fromEntra.results.filter(
                          (e) =>
                              !(e.userId && (results.some((c) => c.from == "user" && String(c.entity.id) == e.userId) ||
                                  payload.principals.some((p) => p.from == "user" && String(p.entity.id) == e.userId))),
                      )
                    : [],
                elevated = isElevated(payload.keys, config.kind),
                allPerms = config.groups.flatMap((g) => g.permissions),
                granted = config.groups
                    .map((g) => ({ ...g, permissions: g.permissions.filter((p) => payload.keys.has(p.key)) }))
                    .filter((g) => g.permissions.length),
                problem = missing();
            return (
                <article class="ProductGrantDialog">
                    <header>
                        <div>
                            <h3>{entity ? $L.l909 : $L.l910}</h3>
                            <p>
                                <i class={$A.icons.ui.shieldDT} />
                                {source?.name}
                            </p>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>

                    <div data-grant-body>
                        <form
                            data-grant-form
                            onsubmit={(e: Event) => {
                                e.preventDefault();
                                save();
                            }}
                        >
                            <fieldset disabled={saving}>
                                {/* 1. WHO */}
                                <section data-step>
                                    <h4>
                                        <span data-step-no>1</span>
                                        {$L.l911}
                                    </h4>
                                    <div data-who>
                                        {payload.principals.map((p, i) => (
                                            <span data-chip={p.from}>
                                                <span data-avatar>
                                                    {p.from == "user" ? (
                                                        initials(p.entity.name)
                                                    ) : (
                                                        <i class={kindIcon[p.from]} />
                                                    )}
                                                </span>
                                                {p.entity.name}
                                                {isSteward(p) && <em>{$L.l890}</em>}
                                                <button
                                                    type="button"
                                                    aria-label={`${$L.l045} ${p.entity.name}`}
                                                    onclick={() => payload.principals.splice(i, 1)}
                                                >
                                                    <i class="vp:i-[hugeicons--cancel-01]" />
                                                </button>
                                            </span>
                                        ))}
                                        <input
                                            type="search"
                                            placeholder={payload.principals.length ? $L.l912 : searchHint()}
                                            aria-label={$L.l911}
                                            value={query}
                                            onfocus={() => (pickerOpen = true)}
                                            // the list closes after a pick (it covered "What they can do"); a click reopens it
                                            onclick={() => (pickerOpen = true)}
                                            onblur={() => setTimeout(() => ((pickerOpen = false), m.redraw()), 150)}
                                            oninput={(e: InputEvent) => {
                                                query = (e.target as HTMLInputElement).value;
                                                pickerOpen = true;
                                                if (directory) fromEntra.run(query);
                                            }}
                                            onkeydown={(e: KeyboardEvent) => {
                                                if (e.key == "Enter") {
                                                    e.preventDefault();
                                                    if (results[0]) {
                                                        payload.principals.push({
                                                            from: results[0].from,
                                                            entity: results[0].entity,
                                                        });
                                                        query = "";
                                                        pickerOpen = false;
                                                    }
                                                } else if (e.key == "Backspace" && !query && payload.principals.length)
                                                    payload.principals.pop();
                                            }}
                                        />
                                    </div>
                                    {pickerOpen && (
                                        <ul data-who-results role="listbox">
                                            {loadingCandidates ? (
                                                <li data-empty>
                                                    <i class={$A.icons.ui.spinnerRing} /> {$L.l914}
                                                </li>
                                            ) : !results.length && !entraResults.length ? (
                                                <li data-empty>{fromEntra.loading ? $L.l5944 : $L.l915}</li>
                                            ) : (
                                                results.map((c) => (
                                                    <li role="option">
                                                        <button
                                                            type="button"
                                                            onmousedown={(e: Event) => e.preventDefault()}
                                                            onclick={() => {
                                                                payload.principals.push({
                                                                    from: c.from,
                                                                    entity: c.entity,
                                                                });
                                                                query = "";
                                                                pickerOpen = false;
                                                            }}
                                                        >
                                                            <span data-avatar data-kind={c.from}>
                                                                {c.from == "user" ? (
                                                                    initials(c.entity.name)
                                                                ) : (
                                                                    <i class={kindIcon[c.from]} />
                                                                )}
                                                            </span>
                                                            <span>
                                                                <b>{c.entity.name}</b>
                                                                <small>{c.detail}</small>
                                                            </span>
                                                            {c.from == "user" && stewards.has(String(c.entity.id)) && (
                                                                <em>{$L.l890}</em>
                                                            )}
                                                        </button>
                                                    </li>
                                                )).concat(
                                                    entraResults.map((e) => (
                                                        <li role="option">
                                                            <button
                                                                type="button"
                                                                onmousedown={(ev: Event) => ev.preventDefault()}
                                                                onclick={() => pickEntra(e)}
                                                            >
                                                                <span data-avatar data-kind="user">
                                                                    {initials(e.name)}
                                                                </span>
                                                                <span>
                                                                    <b>{e.name}</b>
                                                                    <small>{e.email}{!e.userId && ` · ${$L.l5947}`}</small>
                                                                </span>
                                                                {m(EntraChip, e.guest ? { label: $L.l5938, source: e.source } : { source: e.source })}
                                                            </button>
                                                        </li>
                                                    )),
                                                )
                                            )}
                                        </ul>
                                    )}
                                </section>

                                {/* 2. WHAT */}
                                <section data-step>
                                    <h4>
                                        <span data-step-no>2</span>
                                        {$L.l916}
                                    </h4>
                                    <div data-levels role="radiogroup" aria-label={$L.l916}>
                                        {config.levels.map((l) => {
                                            const elevatedLevel = isElevated(l.keys, config.kind);
                                            return (
                                                <button
                                                    type="button"
                                                    role="radio"
                                                    aria-checked={String(level == l.key)}
                                                    onclick={() => {
                                                        level = l.key;
                                                        payload.keys = new Set(l.keys);
                                                    }}
                                                >
                                                    <i class={l.icon} />
                                                    <b>
                                                        {l.label}
                                                        {elevatedLevel && <em data-tag="elevated">{$L.l894}</em>}
                                                    </b>
                                                    <small>{l.detail}</small>
                                                </button>
                                            );
                                        })}
                                        {companyLevels.map((c) => (
                                            <div data-company-level>
                                                <button
                                                    type="button"
                                                    role="radio"
                                                    aria-checked={String(level == `co:${c.id}`)}
                                                    onclick={() => {
                                                        level = `co:${c.id}`;
                                                        payload.keys = new Set(c.permissions);
                                                    }}
                                                >
                                                    <i class="vp:i-[hugeicons--user-star-01]" />
                                                    <b>
                                                        {c.name}
                                                        {c.access == "elevated" && (
                                                            <em data-tag="elevated">{$L.l894}</em>
                                                        )}
                                                    </b>
                                                    <small>
                                                        {c.description ||
                                                            $L.l937.replace("%n%", String(c.permissions.length))}
                                                    </small>
                                                    <small
                                                        data-origin
                                                        title={c.createdBy ? `${$L.l938} · ${c.createdBy}` : undefined}
                                                    >
                                                        {$L.l938}
                                                    </small>
                                                </button>
                                                {canManageLevels && (
                                                    <button
                                                        type="button"
                                                        data-delete-level
                                                        data-confirm={confirmDeleteLevel == c.id ? "" : undefined}
                                                        aria-label={
                                                            confirmDeleteLevel == c.id
                                                                ? $L.l939
                                                                : `${$L.l045} ${c.name}`
                                                        }
                                                        title={
                                                            confirmDeleteLevel == c.id
                                                                ? $L.l939
                                                                : `${$L.l045} ${c.name}`
                                                        }
                                                        onclick={() => deleteLevel(c)}
                                                    >
                                                        <i
                                                            class={
                                                                confirmDeleteLevel == c.id
                                                                    ? "vp:i-[hugeicons--alert-02]"
                                                                    : $A.icons.ui.delete
                                                            }
                                                        />
                                                    </button>
                                                )}
                                            </div>
                                        ))}
                                        <button
                                            type="button"
                                            role="radio"
                                            data-custom
                                            aria-checked={String(level == "custom")}
                                            onclick={() => (level = "custom")}
                                        >
                                            <i class="vp:i-[hugeicons--settings-01]" />
                                            <b>{$L.l917}</b>
                                            <small>{$L.l918}</small>
                                        </button>
                                    </div>
                                    {level == "custom" && (
                                        <div data-custom-perms>
                                            {config.groups.map((g) => {
                                                const on = g.permissions.filter((p) => payload.keys.has(p.key)).length;
                                                return (
                                                    <fieldset>
                                                        <legend>
                                                            <i class={g.icon} />
                                                            {g.label}
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                                                onclick={() =>
                                                                    on == g.permissions.length
                                                                        ? g.permissions.forEach((p) =>
                                                                              payload.keys.delete(p.key),
                                                                          )
                                                                        : g.permissions
                                                                              .filter((p) => !p.danger)
                                                                              .forEach((p) => payload.keys.add(p.key))
                                                                }
                                                            >
                                                                {on == g.permissions.length ? $L.l115 : $L.l114}
                                                            </button>
                                                        </legend>
                                                        {g.permissions.map((p) => (
                                                            <label data-danger={p.danger ? "" : undefined}>
                                                                <input
                                                                    type="checkbox"
                                                                    class={`vp:checkbox vp:checkbox-sm ${p.danger ? "vp:checkbox-error" : "vp:checkbox-primary"}`}
                                                                    checked={payload.keys.has(p.key)}
                                                                    onchange={() =>
                                                                        payload.keys.has(p.key)
                                                                            ? payload.keys.delete(p.key)
                                                                            : payload.keys.add(p.key)
                                                                    }
                                                                />
                                                                <span>
                                                                    <b>
                                                                        {p.label}
                                                                        {isElevated([p.key], config.kind) && (
                                                                            <em data-tag="elevated">{$L.l894}</em>
                                                                        )}
                                                                    </b>
                                                                    <small>{p.detail}</small>
                                                                </span>
                                                            </label>
                                                        ))}
                                                    </fieldset>
                                                );
                                            })}
                                            {/* Reuse: save this selection as a company-wide access level */}
                                            {canManageLevels && !!payload.keys.size && (
                                                <div data-save-level>
                                                    {!newLevel.open ? (
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-soft vp:btn-primary vp:btn-sm"
                                                            onclick={() => (newLevel.open = true)}
                                                        >
                                                            <i class="vp:i-[hugeicons--bookmark-add-02]" />
                                                            {$L.l940}
                                                        </button>
                                                    ) : (
                                                        <>
                                                            <b>{$L.l940}</b>
                                                            <small>{$L.l941}</small>
                                                            <div>
                                                                <input
                                                                    class="vp:input vp:input-sm"
                                                                    placeholder={$L.l942}
                                                                    aria-label={$L.l064}
                                                                    maxlength={60}
                                                                    value={newLevel.name}
                                                                    oncreate={({ dom }) =>
                                                                        (dom as HTMLInputElement).focus()
                                                                    }
                                                                    oninput={(e: InputEvent) =>
                                                                        (newLevel.name = (
                                                                            e.target as HTMLInputElement
                                                                        ).value)
                                                                    }
                                                                    onkeydown={(e: KeyboardEvent) => {
                                                                        // a block: returning false would cancel every keystroke
                                                                        if (e.key == "Enter")
                                                                            (e.preventDefault(), saveLevel());
                                                                    }}
                                                                />
                                                                <input
                                                                    class="vp:input vp:input-sm"
                                                                    placeholder={$L.l943}
                                                                    aria-label={$L.l943}
                                                                    maxlength={240}
                                                                    value={newLevel.description}
                                                                    oninput={(e: InputEvent) =>
                                                                        (newLevel.description = (
                                                                            e.target as HTMLInputElement
                                                                        ).value)
                                                                    }
                                                                />
                                                                <button
                                                                    type="button"
                                                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                                                    disabled={!newLevel.name.trim() || newLevel.busy}
                                                                    onclick={saveLevel}
                                                                >
                                                                    {newLevel.busy ? (
                                                                        <i class={$A.icons.ui.spinnerRing} />
                                                                    ) : (
                                                                        $L.l944
                                                                    )}
                                                                </button>
                                                                <button
                                                                    type="button"
                                                                    class="vp:btn vp:btn-ghost vp:btn-sm"
                                                                    onclick={() => (newLevel.open = false)}
                                                                >
                                                                    {$L.l815}
                                                                </button>
                                                            </div>
                                                            {newLevel.error && (
                                                                <p data-error role="alert">
                                                                    {newLevel.error}
                                                                </p>
                                                            )}
                                                        </>
                                                    )}
                                                </div>
                                            )}
                                        </div>
                                    )}
                                </section>

                                {/* 3. HOW LONG */}
                                <section data-step>
                                    <h4>
                                        <span data-step-no>3</span>
                                        {$L.l919}
                                    </h4>
                                    {m(AccessDurationPicker, { payload, keys: payload.keys, kind: config.kind })}
                                </section>

                                {/* 4. WHY + details */}
                                <section data-step>
                                    <h4>
                                        <span data-step-no>4</span>
                                        {$L.l920}
                                        <small>{$L.l921}</small>
                                    </h4>
                                    <textarea
                                        class="vp:textarea vp:w-full vp:textarea-sm"
                                        rows={2}
                                        placeholder={$L.l922}
                                        value={payload.note}
                                        oninput={(e: InputEvent) =>
                                            (payload.note = (e.target as HTMLTextAreaElement).value)
                                        }
                                    />
                                    <div data-details>
                                        <label>
                                            <span>{$L.l064}</span>
                                            <input
                                                class="vp:input vp:input-sm"
                                                value={nameTouched ? payload.name : autoName()}
                                                oninput={(e: InputEvent) => {
                                                    nameTouched = true;
                                                    payload.name = (e.target as HTMLInputElement).value;
                                                }}
                                            />
                                        </label>
                                        {entity && (
                                            <label data-toggle>
                                                <input
                                                    type="checkbox"
                                                    class="vp:toggle vp:toggle-sm vp:toggle-success"
                                                    checked={payload.status != "disabled"}
                                                    onchange={() =>
                                                        (payload.status =
                                                            payload.status == "disabled" ? "active" : "disabled")
                                                    }
                                                />
                                                <span>{payload.status == "disabled" ? $L.l923 : $L.l924}</span>
                                            </label>
                                        )}
                                    </div>
                                </section>
                            </fieldset>
                        </form>

                        {/* Live preview */}
                        <aside data-grant-preview aria-live="polite">
                            <span data-eyebrow>{$L.l925}</span>
                            {!payload.principals.length ? (
                                <p data-placeholder>{$L.l926}</p>
                            ) : (
                                <p data-sentence>
                                    {payload.principals.map((p, i) => (
                                        <>
                                            {i > 0 && (i == payload.principals.length - 1 ? ` ${$L.l927} ` : ", ")}
                                            <b>{p.entity.name}</b>
                                        </>
                                    ))}{" "}
                                    {$L.l928}
                                </p>
                            )}
                            <ul data-can>
                                {granted.map((g) => (
                                    <li>
                                        <i class={g.icon} />
                                        <span>
                                            <b>{g.label}</b>
                                            <small>{g.permissions.map((p) => p.label).join(", ")}</small>
                                        </span>
                                    </li>
                                ))}
                            </ul>
                            {!!payload.keys.size && payload.keys.size < allPerms.length && (
                                <p data-cannot>
                                    <i class="vp:i-[hugeicons--cancel-circle]" />
                                    {$L.l929}{" "}
                                    {allPerms
                                        .filter((p) => !payload.keys.has(p.key))
                                        .slice(0, 4)
                                        .map((p) => p.label)
                                        .join(", ")}
                                    {allPerms.filter((p) => !payload.keys.has(p.key)).length > 4 ? "…" : ""}
                                </p>
                            )}
                            <p data-until>
                                <i class="vp:i-[hugeicons--timer-02]" />
                                <span>
                                    {$L.l930} <b>{longDate(payload.expiry)}</b>
                                </span>
                            </p>
                            {elevated && (
                                <p data-callout="warning">
                                    <i class="vp:i-[hugeicons--alert-02]" />
                                    {config.elevatedWarning.replace(
                                        "%max%",
                                        String(accessPolicies[config.kind].maxElevatedDays),
                                    )}
                                </p>
                            )}
                            {payload.keys.has(config.deleteKey) && (
                                <p data-callout="danger">
                                    <i class="vp:i-[hugeicons--delete-02]" />
                                    {config.deleteWarning}
                                </p>
                            )}
                        </aside>
                    </div>

                    <footer data-grant-footer>
                        {error ? (
                            <p data-error role="alert">
                                {error}
                            </p>
                        ) : problem ? (
                            <small>{problem}</small>
                        ) : (
                            <small>{$L.l933}</small>
                        )}
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => $U.dialog.close(attrs)}>
                            {$L.l815}
                        </button>
                        {m(FloatingPopper, {
                            options: { mode: "tooltip" },
                            anchor: (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                    disabled={!!problem || saving}
                                    onclick={save}
                                >
                                    <i class={saving ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--user-check-01]"} />
                                    {entity ? $L.l814 : $L.l934}
                                </button>
                            ),
                            content: problem || (entity ? $L.l814 : $L.l934),
                        })}
                    </footer>
                </article>
            );
        },
    };
};

/** Same dialog for connections. */
export const ConnectionGrantDialog: m.Component<ProductGrantDialog> = {
    view: ({ attrs }) => m(ProductGrantDialog, { ...attrs, config: connectionGrantConfig }),
};
