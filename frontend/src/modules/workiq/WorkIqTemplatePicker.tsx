import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";

interface WorkIqTemplatePicker extends VPTypeApp.DialogAttributes {
    kind: WorkIq.Kind;
    pick: (templateId: string | null) => void;
}

const ACCEPT: Record<string, string> = {
    presentation: ".pptx,.potx",
    document: ".docx,.dotx",
    spreadsheet: ".xlsx,.xltx",
    pdf: ".pdf",
};

/**
 * New › Document / Spreadsheet / Presentation › From a template. The company's own templates come first; company admins
 * can upload, rename and remove them here.
 */
export const WorkIqTemplatePicker: m.ClosureComponent<WorkIqTemplatePicker> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "large";
    const state = {
        list: [] as Array<WorkIq.Template>,
        canManage: false,
        loading: true,
        upload: null as null | {
            file: globalThis.File;
            name: string;
            description: string;
            busy: boolean;
            error: string;
        },
        editing: "" as string,
        draft: { name: "", description: "" },
    };
    const load = () =>
        WorkIq.api
            .templates()
            .then((t) => ((state.list = t.items.filter((x) => x.kind == attrs.kind)), (state.canManage = t.canManage)))
            .catch(() => undefined)
            .finally(() => ((state.loading = false), m.redraw()));
    load();
    const choose = (id: string | null) => {
        attrs.pick(id);
        $U.dialog.close(attrs);
    };
    const pickFile = () => {
        const input = document.createElement("input");
        input.type = "file";
        input.accept = ACCEPT[attrs.kind] ?? "";
        input.onchange = () => {
            const file = input.files?.[0];
            if (!file) return;
            state.upload = { file, name: file.name.replace(/\.[^.]+$/, ""), description: "", busy: false, error: "" };
            m.redraw();
        };
        input.click();
    };
    const upload = async () => {
        const u = state.upload!;
        u.busy = true;
        u.error = "";
        try {
            await WorkIq.api.uploadTemplate(u.file, u.name, u.description);
            state.upload = null;
            await load();
        } catch (e: any) {
            u.error = e?.message ?? $L.l104;
        } finally {
            u.busy = false;
            m.redraw();
        }
    };
    const saveEdit = async (t: WorkIq.Template) => {
        await WorkIq.api.updateTemplate(t.id, state.draft);
        state.editing = "";
        await load();
    };
    const remove = async (t: WorkIq.Template) => {
        if (
            !(await WorkIqDialog.confirm({
                title: $L.l2400,
                message: `"${t.name}" — ${$L.l2435}`,
                ok: $L.l2400,
                danger: true,
            }))
        )
            return;
        await WorkIq.api.deleteTemplate(t.id);
        await load();
    };
    const card = (t: WorkIq.Template) =>
        state.editing == t.id ? (
            <div data-template-edit>
                <input
                    class="vp:input vp:w-full vp:input-sm"
                    value={state.draft.name}
                    oninput={(e: Event) => (state.draft.name = (e.target as HTMLInputElement).value)}
                />
                <textarea
                    class="vp:textarea vp:w-full vp:textarea-sm"
                    rows={2}
                    placeholder={$L.l2401}
                    value={state.draft.description}
                    oninput={(e: Event) => (state.draft.description = (e.target as HTMLTextAreaElement).value)}
                />
                <div class="vp:flex vp:justify-end vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => (state.editing = "")}>
                        {$L.l080}
                    </button>
                    <button type="button" class="vp:btn vp:btn-primary vp:btn-xs" onclick={() => saveEdit(t)}>
                        {$L.l047}
                    </button>
                </div>
            </div>
        ) : (
            <div data-template-card>
                <button type="button" onclick={() => choose(t.id)}>
                    <span data-thumb data-org={t.source == "organization"}>
                        <i class={WorkIq.kindIcon[t.kind]} />
                    </span>
                    <b>{t.name}</b>
                    <small>{t.description || (t.by ? `${$L.l2402} ${t.by}` : "")}</small>
                </button>
                {t.source == "organization" && state.canManage && (
                    <span data-template-tools>
                        <button
                            type="button"
                            title={$L.l1969}
                            onclick={() => (
                                (state.editing = t.id),
                                (state.draft = { name: t.name, description: t.description })
                            )}
                        >
                            <i class="vp:i-[solar--pen-linear]" />
                        </button>
                        <button type="button" title={$L.l2400} onclick={() => remove(t)}>
                            <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                        </button>
                    </span>
                )}
            </div>
        );
    return {
        view: () => {
            const org = state.list.filter((t) => t.source == "organization"),
                builtIn = state.list.filter((t) => t.source != "organization");
            const u = state.upload;
            return (
                <article data-workiq-templates>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l2051}</h3>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <section data-template-section>
                        <div data-template-heading>
                            <b>
                                <i class="vp:i-[solar--buildings-2-linear]" /> {$L.l2403}
                            </b>
                            {state.canManage && !u && (
                                <button
                                    type="button"
                                    class="vp:btn vp:rounded-full vp:btn-outline vp:btn-sm"
                                    onclick={pickFile}
                                >
                                    <i class="vp:i-[solar--upload-linear]" /> {$L.l2404}
                                </button>
                            )}
                        </div>
                        {u && (
                            <div data-template-upload>
                                <span class="vp:flex vp:items-center vp:gap-2 vp:text-sm">
                                    <i class="vp:i-[solar--file-linear]" /> {u.file.name}
                                </span>
                                <input
                                    class="vp:input vp:w-full vp:input-sm"
                                    placeholder={$L.l1964}
                                    value={u.name}
                                    oninput={(e: Event) => (u.name = (e.target as HTMLInputElement).value)}
                                />
                                <textarea
                                    class="vp:textarea vp:w-full vp:textarea-sm"
                                    rows={2}
                                    placeholder={$L.l2401}
                                    value={u.description}
                                    oninput={(e: Event) => (u.description = (e.target as HTMLTextAreaElement).value)}
                                />
                                {u.error && <small class="vp:text-error">{u.error}</small>}
                                <div class="vp:flex vp:justify-end vp:gap-2">
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-sm"
                                        onclick={() => (state.upload = null)}
                                    >
                                        {$L.l080}
                                    </button>
                                    <button
                                        type="button"
                                        class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                                        disabled={u.busy || !u.name.trim()}
                                        onclick={upload}
                                    >
                                        <i
                                            class={
                                                u.busy
                                                    ? "vp:i-[svg-spinners--ring-resize]"
                                                    : "vp:i-[solar--upload-linear]"
                                            }
                                        />{" "}
                                        {$L.l2405}
                                    </button>
                                </div>
                            </div>
                        )}
                        {org.length ? (
                            <div data-template-grid>{org.map(card)}</div>
                        ) : (
                            !u && (
                                <p class="vp:text-sm vp:opacity-60">
                                    {state.loading ? "…" : state.canManage ? $L.l2406 : $L.l2407}
                                </p>
                            )
                        )}
                    </section>
                    <section data-template-section>
                        <div data-template-heading>
                            <b>
                                <i class="vp:i-[solar--widget-linear]" /> {$L.l2408}
                            </b>
                        </div>
                        <div data-template-grid>
                            <div data-template-card>
                                <button type="button" onclick={() => choose(null)}>
                                    <span data-thumb>
                                        <i class="vp:i-[solar--add-square-linear]" />
                                    </span>
                                    <b>{$L.l2052}</b>
                                </button>
                            </div>
                            {builtIn.map(card)}
                        </div>
                    </section>
                </article>
            );
        },
    };
};
