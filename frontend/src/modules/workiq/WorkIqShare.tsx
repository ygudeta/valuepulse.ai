import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";
import { WorkIq } from "@modules/workiq/workiq";

interface WorkIqShare extends VPTypeApp.DialogAttributes {
    entity: WorkIq.File;
    callback?: () => void;
    /** opened from an access request: the person and the role they asked for, ready to send */
    prefill?: { userId: number; role?: string };
}

const ROLES: Array<[WorkIq.ShareRole, () => string]> = [
    ["viewer", () => $L.l1997],
    ["commenter", () => $L.l1998],
    ["editor", () => $L.l1999],
    ["owner", () => $L.l2040],
];
const roleLabel = (r: string) => ROLES.find(([k]) => k == r)?.[1]() ?? r;

const initials = (name: string) =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]!.toUpperCase())
        .join("");

/**
 * Share a file or folder (Google Drive style): add people with a role (Owner, Editor, Commenter, Viewer), see and
 * change who has access, and general access by link (restricted by default; files only).
 */
export const WorkIqShare: m.ClosureComponent<WorkIqShare> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    const state = {
        file: attrs.entity,
        access: [] as Array<WorkIq.AccessEntry>,
        busy: false,
        query: "",
        suggestions: [] as Array<WorkIq.Person>,
        picked: [] as Array<WorkIq.Person>,
        role: "editor" as WorkIq.ShareRole,
        searching: false,
        notify: true,
        message: "",
        teams: [] as Array<WorkIq.Team>,
        requests: [] as Array<WorkIq.AccessRequest>,
        /** per request: the role the owner picked (defaults to the one asked for) */
        grant: {} as Record<string, WorkIq.ShareRole>,
    };
    const keyOf = (p: { id?: number; userId?: number; teamKey?: string | null }) =>
        p.teamKey ?? String(p.id ?? p.userId);
    /** opened from an access request: the requester's row is highlighted when they already have some access */
    let highlight = 0;
    const want = attrs.prefill?.role;
    const prefillRole: WorkIq.ShareRole =
        want == "viewer" || want == "commenter" || want == "editor" ? (want as WorkIq.ShareRole) : "editor";
    if (attrs.prefill?.userId)
        Promise.all([
            WorkIq.api.people(""),
            WorkIq.api.access(state.file.id),
            WorkIq.api.requests(state.file.id).catch(() => []),
        ])
            .then(([all, access, requests]) => {
                state.requests = requests;
                const uid = attrs.prefill!.userId;
                state.access = access;
                // a pending request (shown at the top, one click) or access already (change it in the list below)
                if (
                    state.requests.some((r) => r.requesterId == uid) ||
                    access.some((e) => !e.teamKey && e.userId == uid)
                )
                    return void (highlight = uid);
                const p = all.find((x) => x.id == uid);
                if (p && !state.picked.some((x) => x.id == p.id)) state.picked.push(p);
                state.role = prefillRole;
            })
            .catch(() => undefined)
            .finally(m.redraw);
    let timer: number | undefined;
    dialog._screen.size = "small";
    const canManage = () => WorkIq.rank(state.file.role) >= 4;
    const loadAccess = () =>
        WorkIq.api
            .access(state.file.id)
            .then((a) => (state.access = a))
            .finally(() => m.redraw());
    loadAccess();
    const loadRequests = () =>
        WorkIq.api
            .requests(state.file.id)
            .then((r) => (state.requests = r))
            .catch(() => undefined)
            .finally(() => m.redraw());
    if (WorkIq.rank(state.file.role) >= 4) {
        loadRequests();
        WorkIq.api
            .teams()
            .then((t) => (state.teams = t))
            .catch(() => undefined);
    }
    const decide = (r: WorkIq.AccessRequest, approve: boolean) =>
        run(async () => {
            const x = await WorkIq.api.decide(r.id, approve, state.grant[r.id] ?? r.role);
            state.requests = state.requests.filter((q) => q.id != r.id);
            if (approve) await loadAccess();
            $U.toast.open({
                type: "success",
                message: (approve ? $L.l4498 : $L.l4499).replace("%name%", r.name) + (x.emailed ? "" : ` ${$L.l4500}`),
            });
        });
    const search = (q: string) => {
        state.query = q;
        clearTimeout(timer);
        timer = window.setTimeout(async () => {
            state.searching = true;
            const found = await WorkIq.api.people(q).catch(() => []);
            const ql = q.trim().toLowerCase();
            const teams: Array<WorkIq.Person> = state.teams
                .filter((t) => !ql || t.name.toLowerCase().includes(ql))
                .slice(0, 4)
                .map((t) => ({ id: 0, name: t.name, email: "", teamKey: t.key, members: t.members }));
            const taken = new Set([...state.access.map(keyOf), ...state.picked.map(keyOf)]);
            state.suggestions = [...teams, ...found].filter((p) => !taken.has(keyOf(p)));
            state.searching = false;
            m.redraw();
        }, 200);
    };
    const pick = (p: WorkIq.Person) => {
        state.picked.push(p);
        state.query = "";
        state.suggestions = [];
    };
    const run = async (fn: () => Promise<unknown>) => {
        state.busy = true;
        try {
            await fn();
            attrs.callback?.();
        } finally {
            state.busy = false;
            m.redraw();
        }
    };
    const shareSelected = () =>
        run(async () => {
            for (const p of state.picked)
                state.access = p.teamKey
                    ? await WorkIq.api.shareTeam(
                          state.file.id,
                          p.teamKey,
                          state.role == "owner" ? "editor" : state.role,
                      )
                    : await WorkIq.api.share(state.file.id, p.id, state.role);
            // Drive-style: an email (through CollabIQ) to each person, with the optional message (teams: no email)
            let notified = 0,
                why = "";
            const people = state.picked.filter((p) => !p.teamKey);
            if (state.notify)
                for (const p of people) {
                    const r = await WorkIq.api
                        .notify(state.file.id, p.id, state.role, state.message)
                        .catch(() => ({ sent: false, reason: "" }));
                    r.sent ? notified++ : (why = r.reason || why);
                }
            const names = state.picked.map((p) => p.name).join(", ");
            $U.toast.open({
                type: state.notify && notified < people.length ? "warning" : "success",
                message:
                    !state.notify || !people.length
                        ? `${$L.l2041}: ${names}`
                        : notified == people.length
                          ? $L.l4466.replace("%names%", names)
                          : $L.l4467.replace("%names%", names).replace("%why%", why || $L.l104),
            });
            state.picked = [];
            state.message = "";
        });
    const setRole = (e: WorkIq.AccessEntry, role: string) =>
        run(
            async () =>
                (state.access = e.teamKey
                    ? await WorkIq.api.shareTeam(
                          state.file.id,
                          e.teamKey,
                          role == "remove" ? null : (role as WorkIq.ShareRole),
                      )
                    : await WorkIq.api.share(
                          state.file.id,
                          e.userId,
                          role == "remove" ? null : (role as WorkIq.ShareRole),
                      )),
        );
    const setLink = (role: WorkIq.Role | null) =>
        run(async () => (state.file = await WorkIq.api.publicLink(state.file.id, role)));
    const copy = async () => {
        if (!state.file.publicToken) return;
        await navigator.clipboard.writeText(WorkIq.publicUrl(state.file.publicToken)).catch(() => undefined);
        $U.toast.open({ type: "success", message: $L.l2001 });
    };

    return {
        view: () => {
            const f = state.file,
                manage = canManage(),
                isPublic = !!f.publicToken;
            return (
                <article data-workiq-share>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                                {$L.l1976} "{f.name}"
                            </h3>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={state.busy} class="vp:sh-record-grid">
                        {/** Add people */}
                        {manage && WorkIq.can("workiqFileShare") && (
                            <div data-share-add>
                                <div data-share-picker>
                                    {state.picked.map((p) => (
                                        <span class="vp:badge vp:gap-1 vp:badge-soft vp:badge-primary">
                                            {p.teamKey && <i class="vp:i-[solar--users-group-rounded-linear]" />}
                                            {p.name}
                                            <button
                                                type="button"
                                                onclick={() => state.picked.splice(state.picked.indexOf(p), 1)}
                                            >
                                                <i class="vp:i-[solar--close-circle-linear]" />
                                            </button>
                                        </span>
                                    ))}
                                    <input
                                        type="text"
                                        placeholder={$L.l2042}
                                        value={state.query}
                                        oninput={(e: Event) => search((e.target as HTMLInputElement).value)}
                                        onfocus={(e: Event) => search((e.target as HTMLInputElement).value)}
                                        onkeydown={(e: KeyboardEvent) => {
                                            if (e.key == "Enter" && state.suggestions[0])
                                                (e.preventDefault(), pick(state.suggestions[0]));
                                            if (e.key == "Backspace" && !state.query && state.picked.length)
                                                state.picked.pop();
                                        }}
                                    />
                                </div>
                                {state.picked.length > 0 && (
                                    <select
                                        class="vp:select vp:w-auto vp:select-sm"
                                        onchange={(e: Event) =>
                                            (state.role = (e.target as HTMLSelectElement).value as WorkIq.ShareRole)
                                        }
                                    >
                                        {ROLES.map(([r, label]) => (
                                            <option value={r} selected={state.role == r}>
                                                {label()}
                                            </option>
                                        ))}
                                    </select>
                                )}
                                {(state.suggestions.length > 0 || (state.query && !state.searching)) && (
                                    <ul data-share-suggestions class="vp:sh-menu">
                                        {state.suggestions.length ? (
                                            state.suggestions.map((p) => (
                                                <li>
                                                    <a onclick={() => pick(p)}>
                                                        {p.teamKey ? (
                                                            <span data-avatar data-team>
                                                                <i class="vp:i-[solar--users-group-rounded-bold]" />
                                                            </span>
                                                        ) : (
                                                            <span data-avatar>{initials(p.name)}</span>
                                                        )}
                                                        <span class="vp:grid">
                                                            <b>{p.name}</b>
                                                            <small class="vp:opacity-60">
                                                                {p.teamKey
                                                                    ? (p.members == 1 ? $L.l6461 : $L.l4501.replace("%n%", String(p.members ?? 0)))
                                                                    : p.email}
                                                            </small>
                                                        </span>
                                                    </a>
                                                </li>
                                            ))
                                        ) : (
                                            <li class="vp:px-3 vp:py-2 vp:text-sm vp:opacity-60">{$L.l2043}</li>
                                        )}
                                    </ul>
                                )}
                            </div>
                        )}
                        {/** Notify people (Drive-style): an email through CollabIQ, with an optional message */}
                        {manage && state.picked.length > 0 && (
                            <div data-share-notify>
                                <label>
                                    <input
                                        type="checkbox"
                                        class="vp:checkbox vp:checkbox-sm vp:checkbox-primary"
                                        checked={state.notify}
                                        onchange={() => (state.notify = !state.notify)}
                                    />
                                    {$L.l4468}
                                </label>
                                {state.notify && (
                                    <textarea
                                        class="vp:textarea vp:w-full"
                                        rows={3}
                                        placeholder={$L.l4469}
                                        value={state.message}
                                        oninput={(e: Event) =>
                                            (state.message = (e.target as HTMLTextAreaElement).value)
                                        }
                                    />
                                )}
                            </div>
                        )}
                        {/** pending access requests (Drive's "Requests"): approve with a role, or deny */}
                        {manage && state.requests.length > 0 && (
                            <section data-share-requests>
                                <b class="vp:text-sm">
                                    {$L.l4502} <small>{state.requests.length}</small>
                                </b>
                                {state.requests.map((r) => (
                                    <div
                                        data-share-request
                                        data-requested={r.requesterId == highlight ? "" : undefined}
                                    >
                                        <span data-avatar>{initials(r.name)}</span>
                                        <div class="vp:grid vp:min-w-0 vp:grow vp:gap-0.5">
                                            <span class="vp:truncate">
                                                <b>{r.name}</b>{" "}
                                                {$L.l4492.replace("%role%", roleLabel(r.role).toLowerCase())}
                                            </span>
                                            <small class="vp:truncate vp:opacity-60">
                                                {r.email}
                                                {r.current
                                                    ? ` · ${$L.l4503.replace("%role%", roleLabel(r.current).toLowerCase())}`
                                                    : ""}
                                            </small>
                                            {r.message && <q>{r.message}</q>}
                                        </div>
                                        <div data-share-request-actions>
                                            <select
                                                class="vp:select vp:w-auto vp:select-sm"
                                                onchange={(e: Event) =>
                                                    (state.grant[r.id] = (e.target as HTMLSelectElement)
                                                        .value as WorkIq.ShareRole)
                                                }
                                            >
                                                {ROLES.filter(
                                                    ([k]) => k != "owner" && WorkIq.rank(k) > WorkIq.rank(r.current),
                                                ).map(([k, label]) => (
                                                    <option value={k} selected={(state.grant[r.id] ?? r.role) == k}>
                                                        {label()}
                                                    </option>
                                                ))}
                                            </select>
                                            <button
                                                type="button"
                                                class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                                                onclick={() => decide(r, true)}
                                            >
                                                {$L.l4504}
                                            </button>
                                            <button
                                                type="button"
                                                class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                                                onclick={() => decide(r, false)}
                                            >
                                                {$L.l4505}
                                            </button>
                                        </div>
                                    </div>
                                ))}
                            </section>
                        )}
                        {/** People with access */}
                        <b class="vp:text-sm">{$L.l2044}</b>
                        <ul data-share-people>
                            {state.access.map((e) => (
                                <li data-requested={!e.teamKey && e.userId == highlight ? "" : undefined}>
                                    {e.teamKey ? (
                                        <span data-avatar data-team>
                                            <i class="vp:i-[solar--users-group-rounded-bold]" />
                                        </span>
                                    ) : (
                                        <span data-avatar>{initials(e.name || "?")}</span>
                                    )}
                                    <span class="vp:grid vp:min-w-0 vp:grow">
                                        <b class="vp:truncate">{e.name}</b>
                                        <small class="vp:truncate vp:opacity-60">
                                            {e.teamKey ? (e.members == 1 ? $L.l6461 : $L.l4501.replace("%n%", String(e.members ?? 0))) : e.email}
                                            {e.via != "owner" && e.via != "direct" ? ` · ${$L.l2045} "${e.via}"` : ""}
                                        </small>
                                    </span>
                                    {e.via == "owner" ? (
                                        <span class="vp:text-sm vp:opacity-70">{$L.l2040}</span>
                                    ) : manage && e.via == "direct" ? (
                                        <select
                                            class="vp:select vp:w-auto vp:select-sm"
                                            onchange={(ev: Event) => setRole(e, (ev.target as HTMLSelectElement).value)}
                                        >
                                            {ROLES.filter(([r]) => !e.teamKey || r != "owner").map(([r, label]) => (
                                                <option value={r} selected={e.role == r}>
                                                    {label()}
                                                </option>
                                            ))}
                                            <option disabled>──────</option>
                                            <option value="remove">{$L.l2046}</option>
                                        </select>
                                    ) : manage ? (
                                        /** access through a folder: give more on this file (a direct share);
                                         * less or removal happens on the folder */
                                        <select
                                            class="vp:select vp:w-auto vp:select-sm"
                                            title={$L.l4491}
                                            onchange={(ev: Event) => {
                                                const v = (ev.target as HTMLSelectElement).value;
                                                if (v != e.role) setRole(e, v);
                                            }}
                                        >
                                            {ROLES.filter(([r]) => WorkIq.rank(r) >= WorkIq.rank(e.role)).map(
                                                ([r, label]) => (
                                                    <option value={r} selected={e.role == r}>
                                                        {label()}
                                                    </option>
                                                ),
                                            )}
                                        </select>
                                    ) : (
                                        <span class="vp:text-sm vp:opacity-70">{roleLabel(e.role)}</span>
                                    )}
                                </li>
                            ))}
                        </ul>
                        {!manage && <p class="vp:text-xs vp:opacity-60">{$L.l2047}</p>}
                        {/** General access (files only) */}
                        {f.kind != "folder" && (
                            <>
                                <b class="vp:text-sm">{$L.l1994}</b>
                                <div class="vp:flex vp:items-center vp:gap-3">
                                    <i
                                        class={`${isPublic ? "vp:i-[solar--global-linear] vp:text-success" : "vp:i-[solar--lock-keyhole-linear]"} vp:shrink-0 vp:text-2xl`}
                                    />
                                    {manage ? (
                                        <select
                                            class="vp:select vp:w-auto vp:select-sm"
                                            onchange={(e: Event) =>
                                                setLink(
                                                    (e.target as HTMLSelectElement).value == "off"
                                                        ? null
                                                        : ((f.publicRole as WorkIq.Role) ?? "viewer"),
                                                )
                                            }
                                        >
                                            <option value="off" selected={!isPublic}>
                                                {/* shared with people or a team: not "only you" any more */}
                                                {state.access.length > 1 ? $L.l2048 : $L.l1995}
                                            </option>
                                            <option
                                                value="on"
                                                selected={isPublic}
                                                disabled={!isPublic && !WorkIq.can("workiqPublicLink")}
                                            >
                                                {$L.l1996}
                                            </option>
                                        </select>
                                    ) : (
                                        <span class="vp:text-sm">{isPublic ? $L.l1996 : $L.l2048}</span>
                                    )}
                                    {isPublic && manage && (
                                        <select
                                            class="vp:select vp:ml-auto vp:w-auto vp:select-sm"
                                            onchange={(e: Event) =>
                                                setLink((e.target as HTMLSelectElement).value as WorkIq.Role)
                                            }
                                        >
                                            {ROLES.filter(([r]) => r != "owner").map(([r, label]) => (
                                                <option value={r} selected={f.publicRole == r}>
                                                    {label()}
                                                </option>
                                            ))}
                                        </select>
                                    )}
                                </div>
                                {manage && <p class="vp:text-xs vp:opacity-60">{$L.l2002}</p>}
                            </>
                        )}
                    </fieldset>
                    <footer>
                        {isPublic && (
                            <button class="vp:btn vp:rounded-full vp:btn-outline vp:btn-sm" onclick={copy}>
                                <i class="vp:i-[solar--link-round-linear]" />
                                {$L.l2000}
                            </button>
                        )}
                        {state.picked.length ? (
                            <button class="vp:btn vp:ml-auto vp:rounded-full vp:btn-primary" onclick={shareSelected}>
                                <i
                                    class={
                                        state.notify ? "vp:i-[solar--plain-2-linear]" : "vp:i-[solar--user-plus-linear]"
                                    }
                                />
                                {state.notify ? $L.l4470 : $L.l1976}
                            </button>
                        ) : (
                            <button
                                class="vp:btn vp:ml-auto vp:rounded-full vp:btn-primary"
                                onclick={() => $U.dialog.close(attrs)}
                            >
                                {$L.l2049}
                            </button>
                        )}
                    </footer>
                </article>
            );
        },
    };
};
