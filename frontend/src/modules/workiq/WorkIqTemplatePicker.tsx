import m from "mithril";
import { $L } from "@core/locales";
import { DialogControls } from "@elements/DialogControls";
import { WorkIq } from "@modules/workiq/workiq";

interface WorkIqTemplatePicker extends VPTypeApp.DialogAttributes {
    kind: WorkIq.Kind;
    pick: (templateId: string | null) => void;
}

/** New › Document / Spreadsheet / Presentation › From a template. */
export const WorkIqTemplatePicker: m.ClosureComponent<WorkIqTemplatePicker> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "medium";
    const state = { list: [] as Array<{ id: string; kind: WorkIq.Kind; name: string; description: string }> };
    WorkIq.api
        .templates()
        .then((t) => (state.list = t.filter((x) => x.kind == attrs.kind)))
        .finally(() => m.redraw());
    const choose = (id: string | null) => {
        attrs.pick(id);
        import("@core/utilities").then(({ $U }) => $U.dialog.close(attrs));
    };
    return {
        view: () => (
            <article data-workiq-templates>
                <header>
                    <div>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l2051}</h3>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div data-template-grid>
                    <button type="button" onclick={() => choose(null)}>
                        <span data-thumb>
                            <i class="vp:i-[solar--add-square-linear]" />
                        </span>
                        <b>{$L.l2052}</b>
                    </button>
                    {state.list.map((t) => (
                        <button type="button" onclick={() => choose(t.id)}>
                            <span data-thumb>
                                <i class={WorkIq.kindIcon[t.kind]} />
                            </span>
                            <b>{t.name}</b>
                            <small>{t.description}</small>
                        </button>
                    ))}
                </div>
            </article>
        ),
    };
};
