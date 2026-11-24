import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";

type Perm = {
    key: string;
    label: string;
    has: boolean;
    /** role | added | expired | null */
    source: string | null;
    expiresAt?: string | null;
    addedBy?: string | null;
    addedAt?: string | null;
    reason?: string | null;
    canGrant: boolean;
};
type Area = { key: string; label: string; permissions: Array<Perm> };
type DataGrant = {
    id: string;
    kind: string;
    resourceId: string;
    resource: string;
    grant: string;
    via: "person" | "role";
    permissions: Array<string>;
    expiry?: string | null;
    live: boolean;
};
export type UserAccessData = {
    user: { id: string; name: string };
    role: { id: string; name: string } | null;
    areas: Array<Area>;
    grants: Array<DataGrant>;
    canEdit: boolean;
    whyNot?: string | null;
};

interface UserAccess {
    entity: VPTypeUsers.UserLight;
    state: VPTypeApp.ArchetypeState<UserAccessData>;
    dialog: VPTypeApp.DialogAttributes;
}

const KIND: Record<string, { label: () => string; icon: string }> = {
    product: { label: () => $L.l4285, icon: "vp:i-[hugeicons--package]" },
    repository: { label: () => $L.l4286, icon: "vp:i-[hugeicons--grid-table]" },
    connection: { label: () => $L.l4287, icon: "vp:i-[hugeicons--database]" },
    bi_board: { label: () => $L.l4288, icon: "vp:i-[hugeicons--dashboard-square-02]" },
    explorer: { label: () => $L.l4289, icon: "vp:i-[hugeicons--code]" },
};

/**
 * What a person can do: every platform permission by area, ticked when held, saying whether it comes from their role
 * (change the role to change it) or was added for them (optionally until a date). Admins tick more to add them; the
 * server only accepts permissions the admin holds. Below: the data they were granted (products, tables, connections).
 */
export const UserAccess: m.ClosureComponent<UserAccess> = ({ attrs }) => {
    const { state, entity } = attrs;
    state.touched || state.get();
    let draft: Set<string> | null = null, // added permissions being edited ("scope:perm")
        expiresAt = "",
        reason = "",
        filter: "all" | "has" | "missing" = "all",
        search = "",
        open = new Set<string>(),
        saving = false,
        error = "";
    const addedNow = (d: UserAccessData) =>
        new Set(d.areas.flatMap((a) => a.permissions.filter((p) => p.source == "added").map((p) => `${a.key}:${p.key}`)));
    const startEdit = (d: UserAccessData) => {
        draft = addedNow(d);
        expiresAt = "";
        reason = "";
        error = "";
    };
    const changes = (d: UserAccessData) => {
        if (!draft) return { add: 0, remove: 0 };
        const before = addedNow(d);
        return {
            add: [...draft].filter((k) => !before.has(k)).length,
            remove: [...before].filter((k) => !draft!.has(k)).length,
        };
    };
    const save = (d: UserAccessData) => {
        saving = true;
        error = "";
        $U.http
            .query<UserAccessData>({
                method: "PUT",
                url: "/users/:id/access",
                params: { id: entity.id },
                body: { added: [...draft!], expiresAt: expiresAt ? new Date(expiresAt + "T23:59:59").toISOString() : null, reason: reason || null },
            } as any)
            .then((r: any) => {
                state.data = (r?.data ?? r) as UserAccessData;
                draft = null;
                $U.toast.open({ type: "success", message: $L.l4290.replace("%name%", d.user.name) });
            })
            .catch((e: any) => (error = e?.response?.message || e?.message || $L.l104))
            .finally(() => ((saving = false), m.redraw()));
    };
    const fmtDate = (s?: string | null) => (s ? new Date(s).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" }) : "");

    return {
        view: () => {
            const d = state.data;
            if (!state.touched) return m(SkeletonRecord);
            if (!d?.areas) return m(NoData, { state });
            const total = d.areas.reduce((n, a) => n + a.permissions.length, 0),
                held = (a: Area) =>
                    a.permissions.filter((p) => (draft ? p.source == "role" || draft.has(`${a.key}:${p.key}`) : p.has)).length,
                heldAll = d.areas.reduce((n, a) => n + held(a), 0),
                q = search.trim().toLowerCase(),
                ch = changes(d);
            return (
                <div class="UserAccess">
                    {/** summary */}
                    <header data-access-summary>
                        <div>
                            <small>{$L.l093}</small>
                            <b>{d.role?.name ?? "—"}</b>
                        </div>
                        <div>
                            <small>{$L.l4291}</small>
                            <b>
                                {heldAll} <span>/ {total}</span>
                            </b>
                        </div>
                        <div>
                            <small>{$L.l4292}</small>
                            <b>{d.areas.flatMap((a) => a.permissions).filter((p) => p.source == "added").length}</b>
                        </div>
                        {!draft ? (
                            d.canEdit ? (
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" onclick={() => startEdit(d)}>
                                    <i class="vp:i-[hugeicons--key-01]" /> {$L.l4293}
                                </button>
                            ) : (
                                <small data-why-not title={d.whyNot ?? ""}>
                                    <i class="vp:i-[hugeicons--lock]" /> {d.whyNot}
                                </small>
                            )
                        ) : null}
                    </header>

                    {draft && (
                        <div data-access-edit>
                            <p>{$L.l4294.replace("%name%", d.user.name).replace("%role%", d.role?.name ?? "")}</p>
                            <div>
                                <label class="vp:input vp:input-sm">
                                    <span>{$L.l4295}</span>
                                    <input type="date" value={expiresAt} min={new Date(Date.now() + 86400000).toISOString().slice(0, 10)} oninput={(e: Event) => (expiresAt = (e.target as HTMLInputElement).value)} />
                                </label>
                                <label class="vp:input vp:input-sm vp:grow">
                                    <input type="text" placeholder={$L.l4296} value={reason} oninput={(e: Event) => (reason = (e.target as HTMLInputElement).value)} />
                                </label>
                            </div>
                            {error && <p class="vp:text-error vp:text-xs">{error}</p>}
                        </div>
                    )}

                    {/** filters */}
                    <div data-access-tools>
                        <div role="tablist">
                            {(["all", "has", "missing"] as const).map((f) => (
                                <button type="button" role="tab" aria-selected={filter == f ? "true" : "false"} onclick={() => (filter = f)}>
                                    {{ all: $L.l4018, has: $L.l4297, missing: $L.l4298 }[f]}
                                </button>
                            ))}
                        </div>
                        <label class="vp:input vp:input-sm">
                            <i class={$A.icons.ui.searchBold} />
                            <input type="search" placeholder={$L.l4299} value={search} oninput={(e: Event) => (search = (e.target as HTMLInputElement).value)} />
                        </label>
                    </div>

                    {/** areas */}
                    <ul data-access-areas>
                        {d.areas.map((a) => {
                            const perms = a.permissions.filter((p) => {
                                const on = draft ? p.source == "role" || draft.has(`${a.key}:${p.key}`) : p.has;
                                if (filter == "has" && !on) return false;
                                if (filter == "missing" && on) return false;
                                return !q || p.label.toLowerCase().includes(q) || a.label.toLowerCase().includes(q);
                            });
                            if (!perms.length) return null;
                            const n = held(a),
                                expanded = open.has(a.key) || !!q || filter != "all";
                            return (
                                <li data-area data-open={expanded ? "" : undefined}>
                                    <button type="button" data-area-head onclick={() => (open.has(a.key) ? open.delete(a.key) : open.add(a.key))}>
                                        <i class={expanded ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight} />
                                        <b>{a.label}</b>
                                        <span data-meter>
                                            <span style={`width:${(n / a.permissions.length) * 100}%`} />
                                        </span>
                                        <small>
                                            {n}/{a.permissions.length}
                                        </small>
                                    </button>
                                    {expanded && (
                                        <ul data-perms>
                                            {perms.map((p) => {
                                                const k = `${a.key}:${p.key}`,
                                                    fromRole = p.source == "role",
                                                    on = draft ? fromRole || draft.has(k) : p.has,
                                                    editable = !!draft && !fromRole && (p.canGrant || draft.has(k));
                                                return (
                                                    <li data-perm data-on={on ? "" : undefined}>
                                                        <label>
                                                            <input
                                                                type="checkbox"
                                                                class="vp:checkbox vp:checkbox-sm vp:checkbox-primary"
                                                                checked={on}
                                                                disabled={!editable}
                                                                onchange={() => (draft!.has(k) ? draft!.delete(k) : draft!.add(k))}
                                                            />
                                                            <span>{p.label}</span>
                                                        </label>
                                                        {fromRole ? (
                                                            <em data-source="role" title={$L.l4300}>
                                                                {d.role?.name}
                                                            </em>
                                                        ) : p.source == "added" ? (
                                                            <em
                                                                data-source="added"
                                                                title={[p.addedBy && `${$L.l4301} ${p.addedBy}`, p.addedAt && fmtDate(p.addedAt), p.reason].filter(Boolean).join(" · ")}
                                                            >
                                                                {$L.l4302}
                                                                {p.expiresAt ? ` · ${$L.l4303} ${fmtDate(p.expiresAt)}` : ""}
                                                            </em>
                                                        ) : p.source == "expired" ? (
                                                            <em data-source="expired">
                                                                {$L.l4304} {fmtDate(p.expiresAt)}
                                                            </em>
                                                        ) : draft && !p.canGrant ? (
                                                            <em data-source="locked" title={$L.l4305}>
                                                                <i class="vp:i-[hugeicons--lock]" />
                                                            </em>
                                                        ) : null}
                                                    </li>
                                                );
                                            })}
                                        </ul>
                                    )}
                                </li>
                            );
                        })}
                    </ul>

                    {/** data access */}
                    <section data-access-data>
                        <h4>
                            {$L.l4306} <small>{d.grants.length}</small>
                        </h4>
                        {d.grants.length == 0 ? (
                            <p data-none>{$L.l4307}</p>
                        ) : (
                            <ul>
                                {d.grants.map((g) => (
                                    <li data-live={g.live ? "" : undefined}>
                                        <i class={KIND[g.kind]?.icon ?? "vp:i-[hugeicons--key-01]"} />
                                        <div>
                                            <b title={g.resource}>{g.resource}</b>
                                            <small>
                                                {KIND[g.kind]?.label() ?? g.kind} · {g.via == "role" ? $L.l4308.replace("%role%", d.role?.name ?? "") : $L.l4309}
                                                {g.expiry ? ` · ${g.live ? $L.l4303 : $L.l4304} ${fmtDate(g.expiry)}` : ""}
                                            </small>
                                        </div>
                                        <span data-chips>
                                            {g.permissions.slice(0, 3).map((p) => (
                                                <code>{p.replace(/^(product|repository|connection)/, "").replace(/^[A-Z]/, (c) => c.toLowerCase())}</code>
                                            ))}
                                            {g.permissions.length > 3 && <code>+{g.permissions.length - 3}</code>}
                                        </span>
                                    </li>
                                ))}
                            </ul>
                        )}
                    </section>

                    {draft && (
                        <footer data-access-save>
                            <span>
                                {ch.add || ch.remove
                                    ? $L.l4310.replace("%a%", String(ch.add)).replace("%r%", String(ch.remove))
                                    : $L.l4311}
                            </span>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={saving} onclick={() => (draft = null)}>
                                {$L.l4312}
                            </button>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={saving || (!ch.add && !ch.remove)} onclick={() => save(d)}>
                                {saving ? <i class={$A.icons.ui.spinnerRing} /> : <i class="vp:i-[hugeicons--checkmark-circle-02]" />} {$L.l4313}
                            </button>
                        </footer>
                    )}
                </div>
            );
        },
    };
};
