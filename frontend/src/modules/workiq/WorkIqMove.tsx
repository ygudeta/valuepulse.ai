import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";
import { WorkIq } from "@modules/workiq/workiq";

interface WorkIqMove extends VPTypeApp.DialogAttributes {
    files: Array<WorkIq.File>;
    callback?: () => void;
}

/** Organize › Move: browse folders you can add to and move the selection there. */
export const WorkIqMove: m.ClosureComponent<WorkIqMove> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "small";
    const moving = new Set(attrs.files.map((f) => f.id));
    const state = {
        folder: null as string | null,
        path: [] as Array<WorkIq.File>,
        folders: [] as Array<WorkIq.File>,
        busy: false,
    };
    const load = (folder: string | null) => {
        state.folder = folder;
        WorkIq.api
            .list({ parentId: folder })
            .then((r) => {
                state.folders = r.items.filter((x) => x.kind == "folder" && !moving.has(x.id));
                state.path = r.path;
            })
            .finally(() => m.redraw());
    };
    load(null);
    const here = () => state.path[state.path.length - 1];
    const canDrop = () => !state.folder || WorkIq.rank(here()?.role) >= 3;
    const move = async () => {
        state.busy = true;
        try {
            for (const f of attrs.files) await WorkIq.api.patch(f.id, { move: true, parentId: state.folder });
            $U.toast.open({ type: "success", message: `${$L.l2053}: ${here()?.name ?? $L.l1956}` });
            attrs.callback?.();
            $U.dialog.close(attrs);
        } finally {
            state.busy = false;
        }
    };
    return {
        view: () => (
            <article data-workiq-move>
                <header>
                    <div>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                            {$L.l2030}{" "}
                            {attrs.files.length == 1
                                ? `"${attrs.files[0]!.name}"`
                                : `${attrs.files.length} ${$L.l2054}`}
                        </h3>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <fieldset disabled={state.busy} class="vp:sh-record-grid">
                    <nav data-workiq-crumbs class="vp:text-base!">
                        <a onclick={() => load(null)}>{$L.l1956}</a>
                        {state.path.map((p) => [
                            <i class="vp:i-[solar--alt-arrow-right-linear] vp:opacity-60" />,
                            <a onclick={() => load(p.id)}>{p.name}</a>,
                        ])}
                    </nav>
                    <ul data-move-list>
                        {state.folders.length ? (
                            state.folders.map((f) => (
                                <li ondblclick={() => load(f.id)} onclick={() => load(f.id)}>
                                    <i class={WorkIq.kindIcon.folder} />
                                    <span class="vp:grow vp:truncate">{f.name}</span>
                                    <i class="vp:i-[solar--alt-arrow-right-linear] vp:opacity-50" />
                                </li>
                            ))
                        ) : (
                            <li class="vp:text-sm vp:opacity-60">{$L.l2055}</li>
                        )}
                    </ul>
                </fieldset>
                <footer>
                    <button
                        class="vp:btn vp:ml-auto vp:rounded-full vp:btn-primary"
                        disabled={!canDrop() || state.busy}
                        onclick={move}
                    >
                        {$L.l2056}
                    </button>
                </footer>
            </article>
        ),
    };
};
