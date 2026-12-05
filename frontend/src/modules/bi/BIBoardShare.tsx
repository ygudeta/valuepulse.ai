import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { PermissionsList } from "@elements/PermissionsList";

interface BIBoardShare extends VPTypeApp.DialogAttributes {
    entity: VPTypeBI.BoardLight;
}

type Grant = {
    id: string;
    name: string;
    status: string;
    expiry?: string | null;
    owner?: { id: string; name?: string };
    permissions: Array<{ key: string }>;
    principals: Array<{ from: "user" | "role" | string; entity: { id: string | number; name?: string; email?: string } }>;
};
type Who = { kind: "user" | "role"; id: string; name: string; sub?: string };

/** Sharing levels people think in (Delete is never shared: it stays with the owner). */
const LEVELS = [
    { key: "view", label: () => $L.l4420, detail: () => $L.l4421, keys: ["biBoardDetailsRead"] },
    { key: "ai", label: () => $L.l4422, detail: () => $L.l4423, keys: ["biBoardDetailsRead", "biBoardAIChat", "biWidgetAIChat"] },
    { key: "edit", label: () => $L.l4424, detail: () => $L.l4425, keys: ["biBoardDetailsRead", "biBoardAIChat", "biWidgetAIChat", "biBoardUpdate", "biBoardShare"] },
    {
        key: "manage",
        label: () => $L.l4426,
        detail: () => $L.l4427,
        keys: ["biBoardDetailsRead", "biBoardAIChat", "biWidgetAIChat", "biBoardUpdate", "biBoardShare", "biBoardAuditRead", "biBoardPermissionsList", "biBoardPermissionCreate", "biBoardPermissionUpdate", "biBoardPermissionDelete"],
    },
] as const;
const levelOf = (keys: Array<string>) => {
    const set = new Set(keys);
    return [...LEVELS].reverse().find((l) => l.keys.every((k) => set.has(k)))?.key ?? "custom";
};
const errorOf = (e: any) => e?.response?.message || e?.response?.error || e?.message || $L.l104;

/**
 * Share a dashboard like a document: copy its link, add people or roles at a level (Can view / ask AI / edit /
 * manage), change or remove them. Under the hood each share is a grant on the board; a board nobody restricted is
 * open to everyone who can use dashboards, and the first share makes it private to the owner and the people listed.
 */
export const BIBoardShare: m.ClosureComponent<BIBoardShare> = ({ attrs }) => {
    const { entity } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        url = `${location.origin}${$V.routes.list.biboard.replace(":id", String(entity.id))}`,
        me = String($V.user.me?.id ?? ""),
        isOwner = String((entity as any).owner?.id ?? "") == me,
        isAdmin = $U.auth.can($A.permissions.biBoardPermissionCreate, $A.scopes.bi),
        canShare = isOwner || isAdmin || $U.auth.can($A.permissions.biBoardShare, $A.scopes.bi, entity),
        canManageLevel = isOwner || isAdmin,
        path = `/bi/${entity.id}/permissions`;
    let copied = false,
        grants: Array<Grant> | null = null,
        people: Array<Who> = [],
        /** the owner's name: the board record carries only the owner's id */
        ownerName: string = (entity as any).owner?.name ?? (isOwner ? ($V.user.me as any)?.name ?? "" : ""),
        q = "",
        picked: Array<Who> = [],
        level: string = "view",
        busy = false,
        error = "",
        advanced = false,
        advancedState: any = null,
        general: { level: string; canChange: boolean } | null = null;
    dialog._screen.size = "medium";

    const load = () =>
        $U.http
            .query<any>({ url: path, background: true } as any)
            .then((r: any) => (grants = (r?.data ?? r) as Array<Grant>))
            .catch((e) => ((grants = []), (error = errorOf(e))))
            .finally(m.redraw);
    $U.http
        .query<any>({ url: `/bi/${entity.id}/general-access`, background: true } as any)
        .then((r: any) => ((general = r?.data ?? r), m.redraw()))
        .catch(() => undefined);
    const setGeneral = (level: string) =>
        $U.http
            .query<any>({ url: `/bi/${entity.id}/general-access`, method: "PUT", body: { level }, background: true } as any)
            .then((r: any) => {
                general = r?.data ?? r;
                $U.toast.open({ type: "success", message: level == "restricted" ? $L.l4455 : $L.l4456 });
            })
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    if (canShare) {
        load();
        Promise.all([
            $U.http.query<any>({ url: "/users", params: { limit: 500 }, background: true } as any).catch(() => []),
            $U.http.query<any>({ url: "/roles", params: { limit: 200 }, background: true } as any).catch(() => []),
        ]).then(([u, r]: any) => {
            const users = (u?.data ?? u ?? []) as Array<any>,
                roles = (r?.data ?? r ?? []) as Array<any>;
            ownerName ||= users.find((x) => String(x.id) == String((entity as any).owner?.id ?? ""))?.name ?? "";
            people = [
                ...users.filter((x) => String(x.id) != me && x.status != "inactive").map((x) => ({ kind: "user" as const, id: String(x.id), name: x.name, sub: x.email })),
                ...roles.map((x) => ({ kind: "role" as const, id: String(x.id), name: x.name, sub: $L.l4428 })),
            ];
            m.redraw();
        });
    }
    const copy = () =>
        navigator.clipboard
            .writeText(url)
            .then(() => {
                copied = true;
                $U.toast.open({ type: "success", message: $L.l4032 });
                setTimeout(() => ((copied = false), m.redraw()), 2000);
            })
            .catch(() => $U.toast.open({ type: "error", message: $L.l104 }))
            .finally(m.redraw);
    const whoOf = (g: Grant) =>
        g.principals.map((p) => ({ kind: p.from, id: String(p.entity?.id), name: p.entity?.name ?? String(p.entity?.id), sub: p.from == "role" ? $L.l4428 : p.entity?.email }));
    const share = () => {
        const keys = LEVELS.find((l) => l.key == level)!.keys;
        busy = true;
        error = "";
        Promise.all(
            picked.map((w) =>
                $U.http.query({
                    url: path,
                    method: "POST",
                    body: { name: `${$L.l4429} ${w.name}`, status: "active", permissions: [...keys], principals: [{ from: w.kind, entity: w.id }] },
                    background: true,
                } as any),
            ),
        )
            .then(() => {
                $U.toast.open({ type: "success", message: $L.l4430.replace("%n%", String(picked.length)) });
                picked = [];
                q = "";
                return load();
            })
            .catch((e) => (error = errorOf(e)))
            .finally(() => ((busy = false), m.redraw()));
    };
    const setLevel = (g: Grant, key: string) => {
        const keys = LEVELS.find((l) => l.key == key)!.keys;
        $U.http
            .query({
                url: `${path}/${g.id}`,
                method: "PUT",
                body: { name: g.name, status: g.status, expiry: g.expiry ?? null, permissions: [...keys], principals: g.principals.map((p) => ({ from: p.from, entity: String(p.entity?.id) })) },
                background: true,
            } as any)
            .then(load)
            .catch((e) => ((error = errorOf(e)), m.redraw()));
    };
    const remove = (g: Grant) =>
        $U.http
            .query({ url: `${path}/${g.id}`, method: "DELETE", background: true } as any)
            .then(load)
            .catch((e) => ((error = errorOf(e)), m.redraw()));

    return {
        view: () => {
            const text = q.trim().toLowerCase(),
                taken = new Set((grants ?? []).flatMap((g) => whoOf(g).map((w) => `${w.kind}:${w.id}`))),
                suggestions = text
                    ? people
                          .filter((p) => !taken.has(`${p.kind}:${p.id}`) && !picked.some((x) => x.kind == p.kind && x.id == p.id))
                          .filter((p) => `${p.name} ${p.sub ?? ""}`.toLowerCase().includes(text))
                          .slice(0, 8)
                    : [],
                levels = LEVELS.filter((l) => canManageLevel || l.key != "manage");
            return (
                <article class="BIBoardShare">
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                                {$L.l281} “{entity.name}”
                            </h3>
                            <p class="vp:text-xs vp:opacity-70">{$L.l4431}</p>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <div data-share-body>
                        {canShare && (
                            <section data-share-add>
                                <div data-share-input>
                                    <div data-chips>
                                        {picked.map((w) => (
                                            <span data-chip>
                                                <i class={w.kind == "role" ? "vp:i-[hugeicons--user-shield-01]" : "vp:i-[hugeicons--user]"} />
                                                {w.name}
                                                <button type="button" onclick={() => (picked = picked.filter((x) => x != w))}>
                                                    <i class={$A.icons.ui.cancelX} />
                                                </button>
                                            </span>
                                        ))}
                                        <input
                                            type="text"
                                            placeholder={picked.length ? "" : $L.l4432}
                                            value={q}
                                            oninput={(e: Event) => (q = (e.target as HTMLInputElement).value)}
                                            onkeydown={(e: KeyboardEvent) => {
                                                if (e.key == "Enter" && suggestions[0]) ((picked = [...picked, suggestions[0]]), (q = ""));
                                                if (e.key == "Backspace" && !q && picked.length) picked = picked.slice(0, -1);
                                            }}
                                        />
                                    </div>
                                    <select class="vp:select vp:select-sm vp:w-auto" value={level} onchange={(e: Event) => (level = (e.target as HTMLSelectElement).value)}>
                                        {levels.map((l) => (
                                            <option value={l.key}>{l.label()}</option>
                                        ))}
                                    </select>
                                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!picked.length || busy} onclick={share}>
                                        {busy && <i class={$A.icons.ui.spinnerRing} />} {$L.l281}
                                    </button>
                                </div>
                                {suggestions.length > 0 && (
                                    <ul data-suggest>
                                        {suggestions.map((p) => (
                                            <li>
                                                <button type="button" onclick={() => ((picked = [...picked, p]), (q = ""))}>
                                                    <i class={p.kind == "role" ? "vp:i-[hugeicons--user-shield-01]" : "vp:i-[hugeicons--user]"} />
                                                    <span>
                                                        <b>{p.name}</b>
                                                        <small>{p.sub}</small>
                                                    </span>
                                                </button>
                                            </li>
                                        ))}
                                    </ul>
                                )}
                                <small data-level-help>{LEVELS.find((l) => l.key == level)?.detail()}</small>
                            </section>
                        )}
                        {error && <p data-error>{error}</p>}

                        <section data-share-who>
                            <b>{$L.l4433}</b>
                            <ul>
                                <li>
                                    <span data-who-icon>
                                        <i class="vp:i-[hugeicons--crown]" />
                                    </span>
                                    <span>
                                        <b>{ownerName || $L.l4434}</b>
                                        <small>{$L.l4434}</small>
                                    </span>
                                    <em>{$L.l4435}</em>
                                </li>
                                {(grants ?? []).flatMap((g) =>
                                    whoOf(g).map((w) => {
                                        const lv = levelOf(g.permissions.map((p) => p.key)),
                                            mine = String(g.owner?.id ?? "") == me,
                                            editable = canManageLevel || (canShare && mine && lv != "manage");
                                        return (
                                            <li data-inactive={g.status != "active" ? "" : undefined}>
                                                <span data-who-icon>
                                                    <i class={w.kind == "role" ? "vp:i-[hugeicons--user-shield-01]" : "vp:i-[hugeicons--user]"} />
                                                </span>
                                                <span>
                                                    <b>{w.name}</b>
                                                    <small>
                                                        {w.sub}
                                                        {g.expiry ? ` · ${$L.l4303} ${new Date(g.expiry).toLocaleDateString()}` : ""}
                                                    </small>
                                                </span>
                                                {editable ? (
                                                    <select class="vp:select vp:select-xs vp:w-auto" value={lv} onchange={(e: Event) => setLevel(g, (e.target as HTMLSelectElement).value)}>
                                                        {lv == "custom" && <option value="custom">{$L.l4436}</option>}
                                                        {levels.map((l) => (
                                                            <option value={l.key}>{l.label()}</option>
                                                        ))}
                                                    </select>
                                                ) : (
                                                    <em>{LEVELS.find((l) => l.key == lv)?.label() ?? $L.l4436}</em>
                                                )}
                                                {editable && (
                                                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" title={$L.l4371} onclick={() => remove(g)}>
                                                        <i class={$A.icons.ui.cancelX} />
                                                    </button>
                                                )}
                                            </li>
                                        );
                                    }),
                                )}
                            </ul>
                        </section>

                        <section data-share-general data-org={general && (general.level != "restricted" || !grants?.length) ? "" : undefined}>
                            <i class={general && (general.level != "restricted" || !grants?.length) ? "vp:i-[hugeicons--building-03]" : "vp:i-[hugeicons--lock]"} />
                            <div>
                                <b>{$L.l4437}</b>
                                <small>
                                    {general && general.level != "restricted"
                                        ? general.level == "ai"
                                            ? $L.l4457
                                            : $L.l4458
                                        : grants?.length
                                          ? $L.l4438
                                          : $L.l4439}
                                </small>
                            </div>
                            {general?.canChange && (
                                <select class="vp:select vp:select-sm vp:w-auto" value={general.level} onchange={(e: Event) => setGeneral((e.target as HTMLSelectElement).value)}>
                                    {/* not shared with anyone yet, "restricted" still lets everyone with dashboard access
                                        open it (the text below says so): name the option for what it does */}
                                    <option value="restricted">{grants?.length ? $L.l4459 : $L.l6205}</option>
                                    <option value="view">{$L.l4460}</option>
                                    <option value="ai">{$L.l4461}</option>
                                </select>
                            )}
                        </section>

                        <div data-share-link>
                            <i class="vp:i-[hugeicons--link-01]" />
                            <input class="vp:input vp:input-sm vp:w-full" readonly value={url} onclick={(e: Event) => (e.target as HTMLInputElement).select()} />
                            <button type="button" class="vp:btn vp:btn-sm" onclick={copy}>
                                <i class={copied ? "vp:i-[hugeicons--tick-02]" : "vp:i-[hugeicons--copy-01]"} />
                                {copied ? $L.l4033 : $L.l4034}
                            </button>
                        </div>

                        {!canShare && <p class="vp:text-xs vp:opacity-70">{$L.l4036}</p>}
                        {isAdmin && (
                            <details data-share-advanced ontoggle={(e: Event) => (advanced = (e.target as HTMLDetailsElement).open)}>
                                <summary>{$L.l4440}</summary>
                                {advanced &&
                                    m(PermissionsList, {
                                        state: (advancedState ??= $U.http.collection({ status: attrs._status, path: $V.api.endpoints.bi.permissions, params: { id: entity.id } })),
                                        entity,
                                        dialog,
                                        extras: {
                                            from: "biboard",
                                            scope: $A.scopes.bi,
                                            create: $A.permissions.biBoardPermissionCreate,
                                            update: $A.permissions.biBoardPermissionUpdate,
                                            delete: $A.permissions.biBoardPermissionDelete,
                                        },
                                    } as any)}
                            </details>
                        )}
                    </div>
                </article>
            );
        },
    };
};
