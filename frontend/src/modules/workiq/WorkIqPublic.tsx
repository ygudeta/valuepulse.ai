import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { WorkIq } from "@modules/workiq/workiq";

/** A file opened through a public link: no sign-in. Viewers can't save; commenters and editors save back. */
export const WorkIqPublic: m.ClosureComponent = () => {
    const token = m.route.param("token");
    const state = { file: null as WorkIq.File | null, error: "", save: "loading" as WorkIq.SaveState };
    let link: ReturnType<typeof WorkIq.connect> | undefined;
    WorkIq.api
        .publicMeta(token)
        .then((f) => (state.file = f))
        .catch(() => (state.error = $L.l2028))
        .finally(() => m.redraw());
    return {
        onremove: () => link?.disconnect(),
        view: () => {
            const f = state.file,
                app = f ? WorkIq.editorFor(f.name) : null,
                canSave = f?.publicRole == "editor" || f?.publicRole == "commenter";
            return (
                <section data-workiq-editor data-public>
                    <header>
                        {f && <i class={`${WorkIq.kindIcon[f.kind]} vp:text-2xl`} />}
                        <b class="vp:truncate">{f?.name ?? $L.l1947}</b>
                        {f && (
                            <span class="vp:badge vp:badge-sm">
                                {canSave ? (f.publicRole == "editor" ? $L.l1999 : $L.l1998) : $L.l2029}
                            </span>
                        )}
                        {f && canSave && (
                            <span class="vp:text-xs vp:opacity-70">
                                {state.save == "saved"
                                    ? $L.l1989
                                    : state.save == "saving"
                                      ? $L.l1990
                                      : state.save == "dirty"
                                        ? $L.l1991
                                        : ""}
                            </span>
                        )}
                        <span class="vp:grow" />
                        <small class="vp:opacity-60">valuepulse.ai · {$L.l1947}</small>
                    </header>
                    {state.error ? (
                        <div data-workiq-empty>
                            <i class="vp:i-[solar--link-broken-bold-duotone]" />
                            <b>{state.error}</b>
                        </div>
                    ) : f && app ? (
                        <iframe
                            title={f.name}
                            src={WorkIq.editorSrc(app)}
                            allow="fullscreen; clipboard-read; clipboard-write"
                            onload={(e: Event) =>
                                !canSave &&
                                WorkIq.guardViewOnly(e.target as HTMLIFrameElement, () =>
                                    $U.toast.open({ type: "warning", message: $L.l4465 }),
                                )
                            }
                            oncreate={({ dom }) => {
                                link = WorkIq.connect({
                                    frame: dom as HTMLIFrameElement,
                                    app,
                                    name: f.name,
                                    load: () => WorkIq.api.content(token, true),
                                    save: canSave ? (bytes) => WorkIq.api.saveContent(token, bytes, true) : null,
                                    onState: (s) => ((state.save = s), m.redraw()),
                                    autosaveMs: canSave ? 4000 : undefined,
                                });
                            }}
                        />
                    ) : f ? (
                        <div data-workiq-empty>
                            <b>{$L.l2035}</b>
                        </div>
                    ) : (
                        <div class="vp:m-4 vp:grow vp:skeleton vp:rounded-xl" />
                    )}
                </section>
            );
        },
    };
};
