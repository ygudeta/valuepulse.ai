import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqShare } from "@modules/workiq/WorkIqShare";
import { WorkIqAssistant } from "@modules/workiq/WorkIqAssistant";

/** Opens a Work IQ file in its editor (Word, Excel, PowerPoint or PDF), saving back to the company's storage. */
export const WorkIqEditor: m.ClosureComponent = () => {
    const state = {
        file: null as WorkIq.File | null,
        error: "",
        save: "loading" as WorkIq.SaveState,
        saveError: "",
        // PulseIQ panel: open from "Ask PulseIQ" (?ai=1), else as last left
        ai:
            m.route.param("ai") == "1" ||
            (() => {
                try {
                    return localStorage.getItem("workiq.ai") == "1";
                } catch {
                    return false;
                }
            })(),
    };
    let link: ReturnType<typeof WorkIq.connect> | undefined, frame: HTMLIFrameElement | undefined;
    const toggleAi = (v = !state.ai) => {
        state.ai = v;
        try {
            localStorage.setItem("workiq.ai", v ? "1" : "0");
        } catch {}
    };
    const outline = () =>
        ((frame?.contentWindow as any)?.wordcraft?.execute("view.navigationPane", {}) as Promise<unknown>)?.catch(
            () => undefined,
        );
    const id = () => m.route.param("id");
    WorkIq.api
        .get(id())
        .then((f) => (state.file = f))
        .catch((e) => (state.error = e?.response?.message ?? $L.l104))
        .finally(() => m.redraw());

    const label = () =>
        ({
            loading: $L.l1993,
            saved: $L.l1989,
            dirty: $L.l1991,
            saving: $L.l1990,
            error: `${$L.l1992}${state.saveError ? ": " + state.saveError : ""}`,
        })[state.save];

    return {
        onremove: () => link?.disconnect(),
        view: () => {
            const f = state.file,
                app = f ? WorkIq.editorFor(f.name) : null;
            return m(
                PageWrapper,
                { className: "WorkIqEditor", scroll: false },
                <section data-workiq-editor>
                    <header>
                        <a
                            class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                            title={$L.l2031}
                            href={$V.routes.list.workiq}
                            onclick={(e: Event) => (
                                e.preventDefault(),
                                history.length > 1 ? history.back() : m.route.set($V.routes.list.workiq)
                            )}
                        >
                            <i class="vp:i-[solar--arrow-left-linear] vp:text-lg" />
                        </a>
                        {f && <i class={`${WorkIq.kindIcon[f.kind]} vp:text-2xl`} />}
                        <b class="vp:truncate">{f?.name ?? ""}</b>
                        {f && WorkIq.rank(f.role) < 2 && <span class="vp:badge vp:badge-sm">{$L.l2029}</span>}
                        {f && !f.isOwner && (
                            <span class="vp:text-xs vp:opacity-60">
                                {$L.l2040}: {f.owner}
                            </span>
                        )}
                        {f && WorkIq.rank(f.role) >= 2 && (
                            <span data-save-state={state.save} class="vp:text-xs vp:opacity-70">
                                {state.save == "saved" && <i class="vp:i-[solar--cloud-check-linear]" />}
                                {state.save == "saving" && <i class="vp:i-[svg-spinners--ring-resize]" />}
                                {label()}
                            </span>
                        )}
                        <span class="vp:grow" />
                        {f && app == "wordcraft" && (
                            <button
                                class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                                title={$L.l2119}
                                onclick={outline}
                            >
                                <i class="vp:i-[solar--list-arrow-down-linear] vp:text-lg" />
                            </button>
                        )}
                        {f && app && (
                            <button
                                class={`vp:btn vp:rounded-full vp:btn-sm ${state.ai ? "vp:btn-active" : "vp:btn-ghost"}`}
                                title={$L.l2118}
                                onclick={() => toggleAi()}
                            >
                                <i class="vp:i-[octicon--sparkle-fill-24] vp:text-primary" />
                                PulseIQ
                            </button>
                        )}
                        {f && (
                            <button
                                class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                                onclick={() =>
                                    $U.dialog.open(WorkIqShare, {
                                        entity: f,
                                        callback: () =>
                                            WorkIq.api.get(f.id).then((x) => ((state.file = x), m.redraw())),
                                    })
                                }
                            >
                                <i
                                    class={
                                        f.publicToken
                                            ? "vp:i-[solar--global-linear]"
                                            : "vp:i-[solar--lock-keyhole-linear]"
                                    }
                                />
                                {$L.l1976}
                            </button>
                        )}
                    </header>
                    {state.error ? (
                        <div data-workiq-empty>
                            <i class="vp:i-[solar--danger-triangle-bold-duotone]" />
                            <b>{state.error}</b>
                        </div>
                    ) : f && !app ? (
                        <div data-workiq-empty>
                            <i class={WorkIq.kindIcon[f.kind]} />
                            <b>{$L.l2035}</b>
                        </div>
                    ) : f && app ? (
                        <div data-editor-body>
                            <iframe
                                title={f.name}
                                src={WorkIq.editorSrc(app, $V.user.me?.name)}
                                allow="fullscreen; clipboard-read; clipboard-write"
                                oncreate={({ dom }) => {
                                    frame = dom as HTMLIFrameElement;
                                    link = WorkIq.connect({
                                        frame: dom as HTMLIFrameElement,
                                        app,
                                        name: f.name,
                                        load: () => WorkIq.api.content(f.id),
                                        // viewers open a read-only session: nothing is saved back
                                        save:
                                            WorkIq.rank(f.role) >= 2
                                                ? (bytes) =>
                                                      WorkIq.api.saveContent(f.id, bytes).then(
                                                          (x) =>
                                                              (state.file = {
                                                                  ...state.file!,
                                                                  ...x,
                                                                  role: state.file!.role,
                                                              }),
                                                      )
                                                : null,
                                        saveCopy: async (name, bytes) => {
                                            await WorkIq.api.upload([new File([bytes], name)], f.parentId);
                                            $U.toast.open({ type: "success", message: `${$L.l2037}: ${name}` });
                                        },
                                        onState: (s, err) => {
                                            state.save = s;
                                            state.saveError = err ?? "";
                                            m.redraw();
                                        },
                                        autosaveMs: 4000,
                                    });
                                }}
                            />
                            {state.ai &&
                                m(WorkIqAssistant, { file: f, app, frame: () => frame, close: () => toggleAi(false) })}
                        </div>
                    ) : (
                        <div class="vp:m-4 vp:grow vp:skeleton vp:rounded-xl" />
                    )}
                </section>,
            );
        },
    };
};
