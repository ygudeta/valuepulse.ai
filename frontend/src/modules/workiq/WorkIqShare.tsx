import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";
import { WorkIq } from "@modules/workiq/workiq";

interface WorkIqShare extends VPTypeApp.DialogAttributes {
    entity: WorkIq.File;
    callback?: () => void;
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
    };
    let timer: number | undefined;
    dialog._screen.size = "small";
    const canManage = () => WorkIq.rank(state.file.role) >= 4;
    const loadAccess = () =>
        WorkIq.api
            .access(state.file.id)
            .then((a) => (state.access = a))
            .finally(() => m.redraw());
    loadAccess();
    const search = (q: string) => {
        state.query = q;
        clearTimeout(timer);
        timer = window.setTimeout(async () => {
            state.searching = true;
            const found = await WorkIq.api.people(q).catch(() => []);
            const taken = new Set([...state.access.map((a) => a.userId), ...state.picked.map((p) => p.id)]);
            state.suggestions = found.filter((p) => !taken.has(p.id));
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
            for (const p of state.picked) state.access = await WorkIq.api.share(state.file.id, p.id, state.role);
            $U.toast.open({ type: "success", message: `${$L.l2041}: ${state.picked.map((p) => p.name).join(", ")}` });
            state.picked = [];
        });
    const setRole = (e: WorkIq.AccessEntry, role: string) =>
        run(
            async () =>
                (state.access = await WorkIq.api.share(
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
                                                        <span data-avatar>{initials(p.name)}</span>
                                                        <span class="vp:grid">
                                                            <b>{p.name}</b>
                                                            <small class="vp:opacity-60">{p.email}</small>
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
                        {/** People with access */}
                        <b class="vp:text-sm">{$L.l2044}</b>
                        <ul data-share-people>
                            {state.access.map((e) => (
                                <li>
                                    <span data-avatar>{initials(e.name || "?")}</span>
                                    <span class="vp:grid vp:min-w-0 vp:grow">
                                        <b class="vp:truncate">{e.name}</b>
                                        <small class="vp:truncate vp:opacity-60">
                                            {e.email}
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
                                            {ROLES.map(([r, label]) => (
                                                <option value={r} selected={e.role == r}>
                                                    {label()}
                                                </option>
                                            ))}
                                            <option disabled>──────</option>
                                            <option value="remove">{$L.l2046}</option>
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
                                                {$L.l1995}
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
                                <i class="vp:i-[solar--user-plus-linear]" />
                                {$L.l1976}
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
