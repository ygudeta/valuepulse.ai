import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { AccessExpiryBadge, relativeTime } from "@elements/AccessExpiry";

/**
 * "Who has access" — the top of every Permissions tab. Shows everyone who can actually reach the resource,
 * using the same rules as the access check: the owner (and product custodians) always, grantees while their
 * grant is live, and, only while the resource has no grants at all, everyone whose role allows this kind of
 * resource. Roles that can manage permissions are listed too, since they can change who gets in.
 */

type Person = { id: string; name: string; email?: string | null };
type Who = {
    kind: string;
    restricted: boolean;
    owner?: Person | null;
    custodians: Array<Person>;
    grants: Array<{
        grantId: string;
        grantName: string;
        principal: { kind: string; id: string; name: string; detail?: string | null };
        access?: "read" | "elevated" | null;
        permissions: number;
        expiry?: string | null;
        lastUsed?: string | null;
        live: boolean;
    }>;
    roles: Array<{ id: string; name: string; members: number; canView: boolean; canManage: boolean }>;
};

/** Permissions-tab scope -> resource kind understood by /access/:kind/:id/who. */
export const whoKinds: Record<string, { kind: string; noun: string }> = {
    products: { kind: "product", noun: "data products" },
    connections: { kind: "connection", noun: "connections" },
    workflows: { kind: "workflow", noun: "workflows" },
    explorer: { kind: "explorer", noun: "explorer views" },
};

const initials = (name = "") =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]?.toUpperCase())
        .join("") || "?";

const members = (n: number) => (n == 1 ? $L.l956 : $L.l957.replace("%n%", String(n)));

export const WhoHasAccess: m.ClosureComponent<{ scope: string; resourceId: string | number; version?: number }> = ({
    attrs,
}) => {
    let data: Who | null = null,
        loading = true,
        error = "",
        loadedFor = "";
    const load = (scope: string, id: string | number, version?: number) => {
        const key = `${scope}:${id}:${version ?? 0}`;
        if (key == loadedFor) return;
        loadedFor = key;
        const target = whoKinds[scope];
        if (!target) return;
        loading = true;
        $U.http
            .query<Who>({
                url: $V.api.endpoints.access.who,
                method: "GET",
                params: { kind: target.kind, id },
                background: true,
            })
            .then((res: any) => {
                data = (res?.data ?? res) as Who;
                error = "";
            })
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(() => {
                loading = false;
                m.redraw();
            });
    };
    load(attrs.scope, attrs.resourceId, attrs.version);

    return {
        onbeforeupdate: ({ attrs: a }) => load(a.scope, a.resourceId, a.version),
        view: ({ attrs: { scope } }) => {
            const noun = whoKinds[scope]?.noun ?? "";
            if (loading && !data)
                return (
                    <section class="WhoHasAccess" data-loading>
                        <div class="vp:h-24 vp:w-full vp:skeleton" />
                    </section>
                );
            if (error && !data) return null; // the grants list below still works
            const d = data!,
                me = String(($V.user.me as any)?.id ?? ""),
                live = d.grants.filter((g) => g.live),
                lapsed = d.grants.filter((g) => !g.live),
                viewers = d.roles.filter((r) => r.canView),
                managers = d.roles.filter((r) => r.canManage);
            const you = (p: Person) => (p.id == me ? ` ${$L.l958}` : "");
            return (
                <section class="WhoHasAccess" aria-label={$L.l959}>
                    <header>
                        <h4>{$L.l959}</h4>
                        <span data-state={d.restricted ? "restricted" : "open"}>
                            <i
                                class={
                                    d.restricted
                                        ? "vp:i-[hugeicons--square-lock-02]"
                                        : "vp:i-[hugeicons--square-unlock-02]"
                                }
                            />
                            {d.restricted ? $L.l960 : $L.l961}
                        </span>
                    </header>
                    {/* data products follow their General access (grants only add); other kinds close on the first grant */}
                    <p data-explain>
                        {whoKinds[scope]?.kind == "product"
                            ? d.restricted
                                ? $L.l6264
                                : $L.l6265
                            : d.restricted
                              ? $L.l962
                              : $L.l963.replace("%noun%", noun)}
                    </p>

                    <ul>
                        {d.owner && (
                            <li>
                                <span data-avatar>{initials(d.owner.name)}</span>
                                <span data-who>
                                    <b>
                                        {d.owner.name}
                                        {you(d.owner)}
                                    </b>
                                    <small>{d.owner.email}</small>
                                </span>
                                <span data-badge="owner">{$L.l964}</span>
                            </li>
                        )}
                        {d.custodians.map((c) => (
                            <li>
                                <span data-avatar>{initials(c.name)}</span>
                                <span data-who>
                                    <b>
                                        {c.name}
                                        {you(c)}
                                    </b>
                                    <small>{c.email}</small>
                                </span>
                                <span data-badge="steward">{$L.l965}</span>
                            </li>
                        ))}
                        {live.map((g) => (
                            <li>
                                <span data-avatar data-kind={g.principal.kind}>
                                    {g.principal.kind == "user" ? (
                                        initials(g.principal.name)
                                    ) : (
                                        <i class="vp:i-[hugeicons--user-group]" />
                                    )}
                                </span>
                                <span data-who>
                                    <b>
                                        {g.principal.name}
                                        {g.principal.kind == "user" && g.principal.id == me ? ` ${$L.l958}` : ""}
                                    </b>
                                    <small>
                                        {[
                                            g.principal.detail,
                                            g.access == "elevated" ? $L.l863 : g.access == "read" ? $L.l864 : null,
                                            `${$L.l871}: ${relativeTime(g.lastUsed)}`,
                                        ]
                                            .filter(Boolean)
                                            .join(" · ")}
                                    </small>
                                </span>
                                {m(AccessExpiryBadge, { expiry: g.expiry })}
                            </li>
                        ))}
                        {!d.restricted &&
                            viewers.map((r) => (
                                <li data-via-role>
                                    <span data-avatar data-kind="role">
                                        <i class="vp:i-[hugeicons--user-group]" />
                                    </span>
                                    <span data-who>
                                        <b>{$L.l966.replace("%role%", r.name)}</b>
                                        <small>{members(r.members)}</small>
                                    </span>
                                    <span data-badge="open">{$L.l967}</span>
                                </li>
                            ))}
                    </ul>

                    {(!!managers.length || !!lapsed.length) && (
                        <footer>
                            {!!managers.length && (
                                <p>
                                    <i class="vp:i-[hugeicons--user-settings-01]" />
                                    <span>
                                        {$L.l968}{" "}
                                        {managers.map((r, i) => (
                                            <>
                                                {i > 0 && ", "}
                                                <b>{r.name}</b> ({members(r.members)})
                                            </>
                                        ))}
                                    </span>
                                </p>
                            )}
                            {!!lapsed.length && (
                                <p>
                                    <i class="vp:i-[hugeicons--clock-01]" />
                                    <span>
                                        {$L.l969.replace("%n%", String(lapsed.length))}{" "}
                                        {lapsed
                                            .slice(0, 3)
                                            .map((g) => g.principal.name)
                                            .join(", ")}
                                    </span>
                                </p>
                            )}
                        </footer>
                    )}
                </section>
            );
        },
    };
};
