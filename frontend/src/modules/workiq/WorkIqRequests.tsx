import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { WorkIq } from "@modules/workiq/workiq";

interface WorkIqRequests extends VPTypeApp.DialogAttributes {
    requests: Array<WorkIq.AccessRequest>;
    /** after a decision: the page refreshes its badge */
    changed?: () => void;
}

const ROLE_LABEL: Record<string, () => string> = {
    viewer: () => $L.l1997,
    commenter: () => $L.l1998,
    editor: () => $L.l1999,
};
const initials = (name: string) =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]!.toUpperCase())
        .join("");

/**
 * Access requests waiting on me, across my files (Drive's "Requests"): who asked, for which file and role, their
 * message; Share with the asked (or another) role, or Decline. The requester gets an email either way.
 */
export const WorkIqRequests: m.ClosureComponent<WorkIqRequests> = ({ attrs }) => {
    const state = { list: [...attrs.requests], grant: {} as Record<string, string>, busy: "" };
    attrs._screen && (attrs._screen.size = "small");
    const decide = async (r: WorkIq.AccessRequest, approve: boolean) => {
        state.busy = r.id;
        try {
            const x = await WorkIq.api.decide(r.id, approve, state.grant[r.id] ?? r.role);
            state.list = state.list.filter((q) => q.id != r.id);
            $U.toast.open({
                type: "success",
                message: (approve ? $L.l4498 : $L.l4499).replace("%name%", r.name) + (x.emailed ? "" : ` ${$L.l4500}`),
            });
            attrs.changed?.();
            if (!state.list.length) $U.dialog.close(attrs);
        } finally {
            state.busy = "";
            m.redraw();
        }
    };
    return {
        view: () => (
            <article data-workiq-share>
                <header>
                    <div>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l4502}</h3>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <section data-share-requests class="vp:m-4">
                    {state.list.map((r) => (
                        <div data-share-request>
                            <span data-avatar>{initials(r.name)}</span>
                            <div class="vp:grid vp:min-w-0 vp:grow vp:gap-0.5">
                                <span class="vp:truncate">
                                    <b>{r.name}</b>{" "}
                                    {$L.l4492.replace("%role%", (ROLE_LABEL[r.role]?.() ?? r.role).toLowerCase())}
                                </span>
                                <a
                                    class="vp:truncate vp:text-xs vp:text-primary vp:hover:underline"
                                    onclick={() => (
                                        $U.dialog.close(attrs),
                                        m.route.set($V.routes.list.workiqfile, { id: r.fileId })
                                    )}
                                >
                                    <i class={WorkIq.kindIcon[r.fileKind as keyof typeof WorkIq.kindIcon]} />{" "}
                                    {r.fileName}
                                </a>
                                {r.message && <q>{r.message}</q>}
                            </div>
                            <div data-share-request-actions>
                                <select
                                    class="vp:select vp:w-auto vp:select-sm"
                                    onchange={(e: Event) => (state.grant[r.id] = (e.target as HTMLSelectElement).value)}
                                >
                                    {Object.entries(ROLE_LABEL)
                                        .filter(([k]) => WorkIq.rank(k) > WorkIq.rank(r.current))
                                        .map(([k, label]) => (
                                            <option value={k} selected={(state.grant[r.id] ?? r.role) == k}>
                                                {label()}
                                            </option>
                                        ))}
                                </select>
                                <button
                                    type="button"
                                    class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                                    disabled={!!state.busy}
                                    onclick={() => decide(r, true)}
                                >
                                    {$L.l4504}
                                </button>
                                <button
                                    type="button"
                                    class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                                    disabled={!!state.busy}
                                    onclick={() => decide(r, false)}
                                >
                                    {$L.l4505}
                                </button>
                            </div>
                        </div>
                    ))}
                </section>
            </article>
        ),
    };
};
