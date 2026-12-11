import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { PermissionUpsert } from "@elements/PermissionUpsert";
import { AccessExpiryBadge, relativeTime } from "@elements/AccessExpiry";
import { whoKinds } from "@elements/WhoHasAccess";
import {
    ConnectionGrantDialog,
    ProductGrantDialog,
    connectionAccessLevels,
    connectionPermissionGroups,
    productAccessLevels,
    productPermissionGroups,
} from "@elements/ProductGrantDialog";

/**
 * The Permissions tab, in the spirit of Databricks' Permissions and Snowflake's Access tabs, but answering the
 * question people actually have: who can get in, with what, from where, and until when.
 *  - Applied policy: time-bound limits for this kind of resource, and whether it's restricted or open.
 *  - One table of everyone with access: the owner (OWNERSHIP), custodians, direct grants (editable/revocable)
 *    and access inherited from roles (like Databricks' "Inherited" object column).
 *  - Grant / Revoke toolbar with filters by access and source, and a search.
 */

type Who = {
    kind: string;
    restricted: boolean;
    owner?: { id: string; name: string; email?: string | null } | null;
    custodians: Array<{ id: string; name: string; email?: string | null }>;
    grants: Array<{
        grantId: string;
        grantName: string;
        principal: { kind: string; id: string; name: string; detail?: string | null };
        access?: "read" | "elevated" | null;
        permissions: Array<string>;
        expiry?: string | null;
        lastUsed?: string | null;
        live: boolean;
    }>;
    roles: Array<{
        id: string;
        name: string;
        members: number;
        canView: boolean;
        canManage: boolean;
        permissions: Array<string>;
        access?: "read" | "elevated" | null;
    }>;
    policy?: {
        defaultReadDays: number;
        maxReadDays: number;
        defaultElevatedDays: number;
        maxElevatedDays: number;
    } | null;
};

type Row = {
    key: string;
    principal: { kind: string; id: string; name: string; detail?: string | null };
    /** owner | custodian | direct | inherited */
    source: "owner" | "custodian" | "direct" | "inherited";
    sourceLabel: string;
    level: string;
    tone: "owner" | "elevated" | "read" | "manage";
    permissions: Array<string>;
    expiry?: string | null;
    standing?: boolean;
    lastUsed?: string | null;
    live: boolean;
    grantId?: string;
    note?: string;
};

const catalogs: Record<
    string,
    { groups: typeof productPermissionGroups; levels: ReadonlyArray<{ label: string; keys: ReadonlyArray<string> }> }
> = {
    product: { groups: productPermissionGroups, levels: productAccessLevels },
    connection: { groups: connectionPermissionGroups, levels: connectionAccessLevels },
};

const sameKeys = (a: Iterable<string>, b: Iterable<string>) => {
    const x = new Set(a),
        y = new Set(b);
    return x.size == y.size && [...x].every((k) => y.has(k));
};

const humanKey = (k: string) =>
    k
        .replace(/^(product|connection|workflow|explorer)s?/, "")
        .replace(/([a-z])([A-Z])/g, "$1 $2")
        .trim();

const initials = (name = "") =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]?.toUpperCase())
        .join("") || "?";

interface AccessTab {
    state: VPTypeApp.ArchetypeState<VPTypeAuth.Grant, true>;
    entity: { id: any; name?: string; [k: string]: any };
    extras: { from: string; scope: string; create: string; update: string; delete: string };
}

export const AccessTab: m.ClosureComponent<AccessTab> = ({ attrs }) => {
    const { state, entity, extras } = attrs,
        target = whoKinds[extras.scope]!,
        catalog = catalogs[target.kind],
        selected = new Set<string>();
    let who: Who | null = null,
        loading = true,
        busy = false,
        levelFilter: "all" | "owner" | "elevated" | "read" = "all",
        sourceFilter: "all" | "direct" | "inherited" = "all",
        search = "",
        confirmRevoke = false;

    const labelOf = (k: string) =>
        catalog?.groups.flatMap((g) => g.permissions).find((p) => p.key == k)?.label ?? humanKey(k);
    const levelOf = (keys: Array<string>) => {
        if (!keys.length) return $L.l970;
        const all = catalog?.groups.flatMap((g) => g.permissions.map((p) => p.key)) ?? [];
        if (all.length && all.every((k) => keys.includes(k))) return $L.l971; // like ALL PRIVILEGES
        return (
            catalog?.levels.find((l) => sameKeys(l.keys, keys))?.label ?? $L.l972.replace("%n%", String(keys.length))
        );
    };

    const load = () => {
        loading = true;
        state.touched || state.get(); // grant objects, for editing
        return $U.http
            .query<Who>({
                url: $V.api.endpoints.access.who,
                method: "GET",
                params: { kind: target.kind, id: entity.id },
                background: true,
            })
            .then((res: any) => (who = (res?.data ?? res) as Who))
            .catch(() => (who = null))
            .finally(() => {
                loading = false;
                m.redraw();
            });
    };
    const refresh = () => {
        selected.clear();
        confirmRevoke = false;
        state.get();
        return load();
    };

    const openGrant = (grant?: VPTypeAuth.Grant) => {
        const dialog =
            target.kind == "product" ? ProductGrantDialog : target.kind == "connection" ? ConnectionGrantDialog : null;
        if (dialog)
            $U.dialog.open(dialog, {
                state,
                entity: grant,
                source: entity as any,
                callback: refresh,
            } as any);
        else
            $U.dialog.open(PermissionUpsert, {
                state,
                extras,
                entity: grant,
                source: entity as any,
                callback: refresh,
            });
    };

    const revoke = (ids: Array<string>) => {
        if (!ids.length) return;
        busy = true;
        Promise.allSettled(
            ids.map((id) =>
                $U.http.query({
                    method: "DELETE",
                    url: `${state.path}/${id}`,
                    params: { id: entity.id },
                    background: true,
                }),
            ),
        )
            .then((results) => {
                const ok = results.filter((r) => r.status == "fulfilled").length;
                ok && $U.toast.open({ type: "success", message: $L.l973.replace("%n%", String(ok)) });
                ok < ids.length && $U.toast.open({ type: "error", message: $L.l104 });
            })
            .finally(() => {
                busy = false;
                refresh();
            });
    };

    /** Grant names created by "Restrict" (one owner-only grant switches the resource to restricted). */
    const RESTRICT_NAME = "Restricted (owner only)";
    /** Minimal read key per kind for the owner-only grant that marks a resource restricted (not products: they use General access). */
    const restrictKey: Record<string, string> = {
        connection: "connectionDetailsRead",
        workflow: "workflowDetailsRead",
    };
    let confirmRestrict: string | null = null;

    /**
     * Inherited role access can't be revoked on the resource itself (it comes from the role). It applies only while
     * the resource has no grants, so "removing" it means restricting the resource: add an owner-only grant.
     * People keep access only if they own it, are custodians, or are granted. Revoking that grant reopens it.
     */
    const restrict = () => {
        const owner = who?.owner;
        const key = restrictKey[target.kind];
        if (!owner || !key) return;
        busy = true;
        $U.http
            .query({
                method: "POST",
                url: state.path,
                params: { id: entity.id },
                body: {
                    name: RESTRICT_NAME,
                    status: "active",
                    note: $L.l1033,
                    expiry: null,
                    permissions: [key],
                    principals: [{ from: "user", entity: String(owner.id) }],
                },
                background: true,
            })
            .then(() => $U.toast.open({ type: "success", message: $L.l1034 }))
            .catch((e: any) =>
                $U.toast.open({ type: "error", message: e?.response?.message || e?.response || $L.l104 }),
            )
            .finally(() => {
                busy = false;
                confirmRestrict = null;
                refresh();
            });
    };
    const ask = (key: string) => (confirmRestrict == key ? restrict() : (confirmRestrict = key));

    const expireIn = (grantId: string, days: number) => {
        busy = true;
        $U.http
            .query({
                url: $V.api.endpoints.accessRisk.expire,
                method: "POST",
                params: { grant: grantId },
                body: { days },
                background: true,
            })
            .then(() => $U.toast.open({ type: "success", message: $L.l974.replace("%n%", String(days)) }))
            .catch((e: any) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(() => {
                busy = false;
                refresh();
            });
    };

    load();

    /**
     * Products: General access (who can open it: company or restricted — grants only add), sensitivity, and who can
     * find it (organization, or hidden to all but those it's shared with)
     */
    let audience: {
        audience: string;
        sensitivity: string;
        generalAccess?: "company" | "restricted";
        generalAccessExplicit?: boolean;
        department?: { id: string; name: string } | null;
        groups?: Array<{ kind: string; id: string; name: string; level: string }>;
        canChange: boolean;
    } | null = null;
    const loadAudience = () =>
        target.kind == "product" &&
        $U.http
            .query<any>({ url: `/products/${entity.id}/audience`, background: true } as any)
            .then((r: any) => ((audience = r?.data ?? r), m.redraw()))
            .catch(() => undefined);
    const setAudience = (value: string, field: "audience" | "sensitivity" | "generalAccess" = "audience") =>
        $U.http
            .query<any>({
                url: `/products/${entity.id}/audience`,
                method: "PUT",
                body: { [field]: value },
                background: true,
            } as any)
            .then((r: any) => {
                audience = r?.data ?? r;
                if (field == "generalAccess") {
                    $U.toast.open({
                        type: "success",
                        message: $L.l6266.replace("%v%", value == "restricted" ? $L.l960 : $L.l6251),
                    });
                    load(); // the table below: roles count again (or not)
                }
                m.redraw();
            })
            .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message || $L.l104 }));
    /** Restricting takes access away from people who only had it through their role: confirm first */
    let confirmGeneral = false;
    const pickGeneral = (value: string, select?: HTMLSelectElement) => {
        if (value == "restricted" && audience?.generalAccess != "restricted") {
            confirmGeneral = true;
            // keep showing the current value until confirmed
            select && (select.value = audience?.generalAccess ?? "company");
            return;
        }
        confirmGeneral = false;
        setAudience(value, "generalAccess");
    };
    loadAudience();

    return {
        view: () => {
            const me = String(($V.user.me as any)?.id ?? ""),
                canCreate = $U.auth.can(extras.create, extras.scope, entity as any),
                canUpdate = $U.auth.can(extras.update, extras.scope, entity as any),
                canDelete = $U.auth.can(extras.delete, extras.scope, entity as any),
                rows: Array<Row> = [];
            /** Days the quick action would set; only offered when it actually shortens access. */
            const quickDays = (row: Row) =>
                row.tone == "elevated" ? Math.min(7, who?.policy?.defaultElevatedDays ?? 7) : 7;
            const shortens = (row: Row) =>
                !row.expiry || Date.parse(row.expiry) > Date.now() + quickDays(row) * 86_400_000;

            if (who) {
                if (who.owner)
                    rows.push({
                        key: "owner",
                        principal: { kind: "user", id: who.owner.id, name: who.owner.name, detail: who.owner.email },
                        source: "owner",
                        sourceLabel: $L.l975,
                        level: $L.l976,
                        tone: "owner",
                        permissions: [],
                        standing: true,
                        live: true,
                    });
                who.custodians.forEach((c) =>
                    rows.push({
                        key: `cust:${c.id}`,
                        principal: { kind: "user", id: c.id, name: c.name, detail: c.email },
                        source: "custodian",
                        sourceLabel: $L.l965,
                        level: $L.l977,
                        tone: "owner",
                        permissions: [],
                        standing: true,
                        live: true,
                    }),
                );
                who.grants.forEach((g) =>
                    rows.push({
                        key: `grant:${g.grantId}:${g.principal.kind}:${g.principal.id}`,
                        principal: g.principal,
                        source: "direct",
                        sourceLabel: $L.l978,
                        // an old owner-only "Restrict" grant no longer keeps a product restricted (General access does)
                        note:
                            g.grantName == RESTRICT_NAME && target.kind != "product"
                                ? $L.l1035
                                : g.grantName || undefined,
                        level: levelOf(g.permissions),
                        tone: g.access == "elevated" ? "elevated" : "read",
                        permissions: g.permissions,
                        expiry: g.expiry,
                        lastUsed: g.lastUsed,
                        live: g.live,
                        grantId: g.grantId,
                    }),
                );
                who.roles.forEach((r) => {
                    // Viewing via role only counts while nothing is granted; managing access always counts.
                    if (who!.restricted && !r.canManage) return;
                    rows.push({
                        key: `role:${r.id}`,
                        principal: {
                            kind: "role",
                            id: r.id,
                            name: r.name,
                            detail: r.members == 1 ? $L.l956 : $L.l957.replace("%n%", String(r.members)),
                        },
                        source: "inherited",
                        sourceLabel: $L.l979.replace("%role%", r.name),
                        level: who!.restricted ? $L.l980 : levelOf(r.permissions),
                        tone: who!.restricted ? "manage" : r.access == "elevated" ? "elevated" : "read",
                        permissions: r.permissions,
                        standing: true,
                        live: true,
                        note: who!.restricted ? $L.l981 : undefined,
                    });
                });
            }

            const q = search.trim().toLowerCase(),
                visible = rows.filter(
                    (r) =>
                        (levelFilter == "all" ||
                            (levelFilter == "owner"
                                ? r.tone == "owner"
                                : r.tone == levelFilter || (levelFilter == "elevated" && r.tone == "manage"))) &&
                        (sourceFilter == "all" ||
                            (sourceFilter == "direct" ? r.source == "direct" : r.source != "direct")) &&
                        (!q ||
                            `${r.principal.name} ${r.principal.detail ?? ""} ${r.sourceLabel}`
                                .toLowerCase()
                                .includes(q)),
                ),
                selectable = visible.filter((r) => r.grantId),
                selectedIds = [...selected],
                policy = who?.policy;

            return (
                <div class="AccessTab" data-busy={busy ? "" : undefined}>
                    {/* General access (products): who can open it (company or restricted; grants only add),
                        sensitivity, and who can find it */}
                    {audience && (
                        <section
                            data-general-access
                            data-restricted={audience.generalAccess == "restricted" ? "" : undefined}
                        >
                            <i
                                class={
                                    audience.generalAccess == "restricted"
                                        ? "vp:i-[hugeicons--lock]"
                                        : "vp:i-[hugeicons--building-03]"
                                }
                            />
                            <div>
                                <h4>{$L.l1994}</h4>
                                <p data-ga-open>
                                    <b>{audience.generalAccess == "restricted" ? $L.l960 : $L.l6251}:</b>{" "}
                                    {audience.generalAccess == "restricted" ? $L.l6253 : $L.l6252}
                                </p>
                                {/* what the labels add on top (an Internal, findable product needs no extra line) */}
                                {(audience.sensitivity != "internal" || audience.audience == "restricted") && (
                                    <p data-ga-labels>
                                        {audience.sensitivity == "restricted"
                                            ? $L.l5146
                                            : audience.sensitivity == "confidential"
                                              ? $L.l5145
                                              : $L.l5121}
                                    </p>
                                )}
                                {audience.department && (
                                    <p data-dept-groups>
                                        <b>
                                            {$L.l094}: {audience.department.name}
                                        </b>
                                        {" · "}
                                        {audience.groups?.length
                                            ? audience.groups
                                                  .map((g) => `${g.name} (${g.level == "read" ? $L.l5123 : $L.l5124})`)
                                                  .join(", ")
                                            : $L.l5144}
                                    </p>
                                )}
                            </div>
                            <span data-ga-controls>
                                <label>
                                    <small>{$L.l6250}</small>
                                    <select
                                        class="vp:select vp:select-sm"
                                        data-ga-select
                                        disabled={!audience.canChange || busy}
                                        onchange={(e: Event) =>
                                            pickGeneral(
                                                (e.target as HTMLSelectElement).value,
                                                e.target as HTMLSelectElement,
                                            )
                                        }
                                    >
                                        {/* Confidential and stricter data needs a grant or request: Company would mislead */}
                                        <option
                                            value="company"
                                            selected={audience.generalAccess != "restricted"}
                                            disabled={audience.sensitivity != "internal"}
                                        >
                                            {$L.l6251}
                                        </option>
                                        <option value="restricted" selected={audience.generalAccess == "restricted"}>
                                            {$L.l960}
                                        </option>
                                    </select>
                                    {audience.sensitivity != "internal" && <small data-ga-why>{$L.l6267}</small>}
                                </label>
                                <label>
                                    <small>{$L.l1475}</small>
                                    <select
                                        class="vp:select vp:select-sm"
                                        disabled={!audience.canChange}
                                        onchange={(e: Event) =>
                                            setAudience((e.target as HTMLSelectElement).value, "sensitivity")
                                        }
                                    >
                                        {(["internal", "confidential", "restricted"] as const).map((v) => (
                                            <option value={v} selected={audience!.sensitivity == v}>
                                                {v == "internal" ? $L.l1468 : v == "confidential" ? $L.l1469 : $L.l960}
                                            </option>
                                        ))}
                                    </select>
                                </label>
                                <label>
                                    <small>{$L.l5122}</small>
                                    <select
                                        class="vp:select vp:select-sm"
                                        disabled={!audience.canChange}
                                        onchange={(e: Event) => setAudience((e.target as HTMLSelectElement).value)}
                                    >
                                        <option value="organization" selected={audience.audience != "restricted"}>
                                            {$L.l6262}
                                        </option>
                                        <option value="restricted" selected={audience.audience == "restricted"}>
                                            {$L.l6263}
                                        </option>
                                    </select>
                                </label>
                            </span>
                            {confirmGeneral && (
                                <div data-ga-confirm role="alertdialog" aria-label={$L.l6254}>
                                    <b>{$L.l6254}</b>
                                    <p>{$L.l6255}</p>
                                    <span>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-warning vp:btn-sm"
                                            onclick={() => ((confirmGeneral = false), setAudience("restricted", "generalAccess"))}
                                        >
                                            <i class="vp:i-[hugeicons--square-lock-02]" />
                                            {$L.l6256}
                                        </button>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-ghost vp:btn-sm"
                                            onclick={() => (confirmGeneral = false)}
                                        >
                                            {$L.l080}
                                        </button>
                                    </span>
                                </div>
                            )}
                        </section>
                    )}
                    {/* Applied policy */}
                    <section data-policy-card>
                        <div>
                            <h4>{$L.l982}</h4>
                            {who && (
                                <span data-state={who.restricted ? "restricted" : "open"}>
                                    <i
                                        class={
                                            who.restricted
                                                ? "vp:i-[hugeicons--square-lock-02]"
                                                : "vp:i-[hugeicons--square-unlock-02]"
                                        }
                                    />
                                    {who.restricted ? $L.l960 : $L.l961}
                                </span>
                            )}
                        </div>
                        <ul>
                            {policy && (
                                <li>
                                    <i class="vp:i-[hugeicons--timer-02]" />
                                    <span>
                                        <b>{$L.l983}</b>{" "}
                                        {$L.l984
                                            .replace("%r%", String(policy.maxReadDays))
                                            .replace("%e%", String(policy.maxElevatedDays))}
                                    </span>
                                </li>
                            )}
                            {who && (
                                <li>
                                    <i
                                        class={
                                            who.restricted
                                                ? "vp:i-[hugeicons--user-check-01]"
                                                : "vp:i-[hugeicons--alert-02]"
                                        }
                                    />
                                    <span>
                                        {target.kind == "product"
                                            ? who.restricted
                                                ? $L.l6264
                                                : $L.l6265
                                            : who.restricted
                                              ? $L.l962
                                              : $L.l963.replace("%noun%", target.noun)}
                                    </span>
                                    {/* products restrict through General access above; grants only add access there */}
                                    {!who.restricted && canCreate && who.owner && restrictKey[target.kind] && target.kind != "product" && (
                                        <button
                                            type="button"
                                            data-restrict
                                            class={`vp:btn vp:btn-xs ${confirmRestrict == "card" ? "vp:btn-warning" : ""}`}
                                            disabled={busy}
                                            onclick={() => ask("card")}
                                        >
                                            <i class="vp:i-[hugeicons--square-lock-02]" />
                                            {confirmRestrict == "card" ? $L.l1037 : $L.l1038}
                                        </button>
                                    )}
                                </li>
                            )}
                        </ul>
                    </section>

                    {/* Toolbar */}
                    <div data-access-toolbar>
                        <div class="vp:join">
                            {canCreate && (
                                <button
                                    type="button"
                                    class="vp:join-item vp:btn vp:btn-primary vp:btn-sm"
                                    disabled={busy}
                                    onclick={() => openGrant()}
                                >
                                    <i class={$A.icons.ui.plus} />
                                    {$L.l934}
                                </button>
                            )}
                            {canDelete &&
                                m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            type="button"
                                            class={`vp:join-item vp:btn vp:btn-sm ${confirmRevoke ? "vp:btn-error" : ""}`}
                                            disabled={busy || !selectedIds.length}
                                            onclick={() =>
                                                confirmRevoke ? revoke(selectedIds) : (confirmRevoke = true)
                                            }
                                        >
                                            {confirmRevoke
                                                ? $L.l985.replace("%n%", String(selectedIds.length))
                                                : selectedIds.length
                                                  ? `${$L.l878} (${selectedIds.length})`
                                                  : $L.l878}
                                        </button>
                                    ),
                                    content: selectedIds.length ? $L.l878 : $L.l1036,
                                })}
                        </div>
                        <select
                            class="vp:select vp:select-sm"
                            aria-label={$L.l870}
                            value={levelFilter}
                            onchange={(e: Event) => (levelFilter = (e.target as HTMLSelectElement).value as any)}
                        >
                            <option value="all">{$L.l986}</option>
                            <option value="owner">{$L.l976}</option>
                            <option value="elevated">{$L.l863}</option>
                            <option value="read">{$L.l864}</option>
                        </select>
                        <select
                            class="vp:select vp:select-sm"
                            aria-label={$L.l987}
                            value={sourceFilter}
                            onchange={(e: Event) => (sourceFilter = (e.target as HTMLSelectElement).value as any)}
                        >
                            <option value="all">{$L.l988}</option>
                            <option value="direct">{$L.l978}</option>
                            <option value="inherited">{$L.l989}</option>
                        </select>
                        <label class="vp:input vp:input-sm" data-search>
                            <i class={$A.icons.ui.searchLens} />
                            <input
                                type="search"
                                placeholder={$L.l990}
                                value={search}
                                oninput={(e: InputEvent) => (search = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                    </div>

                    {/* Everyone with access */}
                    <div data-access-table>
                        <table class="vp:table vp:table-sm">
                            <thead>
                                <tr>
                                    <th>
                                        {canDelete && !!selectable.length && (
                                            <input
                                                type="checkbox"
                                                class="vp:checkbox vp:checkbox-xs"
                                                aria-label={$L.l114}
                                                checked={selectable.every((r) => selected.has(r.grantId!))}
                                                onchange={(e: Event) =>
                                                    (e.target as HTMLInputElement).checked
                                                        ? selectable.forEach((r) => selected.add(r.grantId!))
                                                        : selectable.forEach((r) => selected.delete(r.grantId!))
                                                }
                                            />
                                        )}
                                    </th>
                                    <th>{$L.l991}</th>
                                    <th>{$L.l870}</th>
                                    <th>{$L.l987}</th>
                                    <th>{$L.l874}</th>
                                    <th>{$L.l871}</th>
                                    <th />
                                </tr>
                            </thead>
                            <tbody>
                                {loading && !who ? (
                                    <tr>
                                        <td colspan={7}>
                                            <div class="vp:h-16 vp:w-full vp:skeleton" />
                                        </td>
                                    </tr>
                                ) : !visible.length ? (
                                    <tr>
                                        <td colspan={7} data-empty>
                                            {$L.l992}
                                        </td>
                                    </tr>
                                ) : (
                                    visible.map((r) => {
                                        const grant = r.grantId
                                                ? state.data?.find((g) => String(g.id) == r.grantId)
                                                : undefined,
                                            isMe = r.principal.kind == "user" && r.principal.id == me;
                                        return (
                                            <tr
                                                key={r.key}
                                                data-live={r.live ? undefined : "no"}
                                                data-selected={r.grantId && selected.has(r.grantId) ? "" : undefined}
                                            >
                                                <td>
                                                    {r.grantId && canDelete && (
                                                        <input
                                                            type="checkbox"
                                                            class="vp:checkbox vp:checkbox-xs"
                                                            aria-label={r.principal.name}
                                                            checked={selected.has(r.grantId)}
                                                            onchange={() => (
                                                                selected.has(r.grantId!)
                                                                    ? selected.delete(r.grantId!)
                                                                    : selected.add(r.grantId!),
                                                                (confirmRevoke = false)
                                                            )}
                                                        />
                                                    )}
                                                </td>
                                                <td>
                                                    <div data-principal>
                                                        <span data-avatar data-kind={r.principal.kind}>
                                                            {r.principal.kind == "user" ? (
                                                                initials(r.principal.name)
                                                            ) : (
                                                                <i class="vp:i-[hugeicons--user-group]" />
                                                            )}
                                                        </span>
                                                        <span>
                                                            <b>
                                                                {r.principal.name}
                                                                {isMe && <em>{$L.l958}</em>}
                                                            </b>
                                                            <small>{r.principal.detail}</small>
                                                        </span>
                                                    </div>
                                                </td>
                                                <td>
                                                    {m(FloatingPopper, {
                                                        options: { mode: "tooltip" },
                                                        anchor: (
                                                            <span data-level={r.tone}>
                                                                {r.tone == "owner" && (
                                                                    <i class="vp:i-[hugeicons--key-01]" />
                                                                )}
                                                                {r.level}
                                                            </span>
                                                        ),
                                                        content: (
                                                            <div class="vp:max-w-72 vp:text-xs">
                                                                {r.tone == "owner"
                                                                    ? $L.l993
                                                                    : r.permissions.map(labelOf).join(", ") || $L.l970}
                                                            </div>
                                                        ),
                                                    })}
                                                </td>
                                                <td>
                                                    <span data-source={r.source}>
                                                        {r.source == "inherited" && (
                                                            <i class="vp:i-[hugeicons--arrow-turn-down]" />
                                                        )}
                                                        {r.sourceLabel}
                                                    </span>
                                                    {r.note && <small data-note>{r.note}</small>}
                                                </td>
                                                <td>
                                                    {r.standing ? (
                                                        <span data-expiry="standing">{$L.l994}</span>
                                                    ) : (
                                                        m(AccessExpiryBadge, { expiry: r.expiry })
                                                    )}
                                                </td>
                                                <td>
                                                    <span data-muted={r.lastUsed ? undefined : ""}>
                                                        {r.source == "direct" ? relativeTime(r.lastUsed) : "—"}
                                                    </span>
                                                </td>
                                                <td>
                                                    {r.source == "inherited" &&
                                                        !who?.restricted &&
                                                        target.kind != "product" &&
                                                        canCreate &&
                                                        who?.owner &&
                                                        restrictKey[target.kind] && (
                                                            <div data-row-actions>
                                                                {m(FloatingPopper, {
                                                                    options: { mode: "tooltip" },
                                                                    anchor: (
                                                                        <button
                                                                            type="button"
                                                                            class={`vp:btn vp:btn-xs ${confirmRestrict == r.key ? "vp:btn-warning" : "vp:btn-ghost"}`}
                                                                            disabled={busy}
                                                                            onclick={() => ask(r.key)}
                                                                        >
                                                                            {confirmRestrict == r.key
                                                                                ? $L.l1037
                                                                                : $L.l1039}
                                                                        </button>
                                                                    ),
                                                                    content: (
                                                                        <div class="vp:max-w-72">
                                                                            {$L.l1040.replace(
                                                                                "%role%",
                                                                                r.principal.name,
                                                                            )}
                                                                        </div>
                                                                    ),
                                                                })}
                                                            </div>
                                                        )}
                                                    {r.grantId && (
                                                        <div data-row-actions>
                                                            {policy && r.live && canUpdate && shortens(r) && (
                                                                <button
                                                                    type="button"
                                                                    class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                                                                    disabled={busy}
                                                                    aria-label={$L.l877.replace(
                                                                        "%n%",
                                                                        String(quickDays(r)),
                                                                    )}
                                                                    title={$L.l877.replace("%n%", String(quickDays(r)))}
                                                                    onclick={() => expireIn(r.grantId!, quickDays(r))}
                                                                >
                                                                    <i class="vp:i-[hugeicons--timer-02]" />
                                                                </button>
                                                            )}
                                                            {canUpdate && grant && (
                                                                <button
                                                                    type="button"
                                                                    class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                                                                    aria-label={$L.l044}
                                                                    title={$L.l044}
                                                                    onclick={() => openGrant(grant)}
                                                                >
                                                                    <i class={$A.icons.ui.edit} />
                                                                </button>
                                                            )}
                                                        </div>
                                                    )}
                                                </td>
                                            </tr>
                                        );
                                    })
                                )}
                            </tbody>
                        </table>
                    </div>
                </div>
            );
        },
    };
};
