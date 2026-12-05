import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { FormInput } from "@elements/FormInput";
import { FormTextarea } from "@elements/FormTextarea";
import { FormToggle } from "@elements/FormToggle";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";

interface QueryUpsert extends VPTypeApp.DialogAttributes {
    entity: VPTypeExplorer.Query;
    callback?: (query?: VPTypeExplorer.Query) => void;
}

export const QueryUpsert: m.ClosureComponent<QueryUpsert> = ({ attrs }) => {
    let generated = null as null | VPTypeExplorer.Query;
    const { entity, callback } = attrs,
        isSaved = entity._saved !== false,
        status = {
            save: { busy: false },
            generate: { busy: false },
        },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        payload = {
            name: "",
            note: "",
            input: "",
            pinned: false,
            repository: null,
            source: { from: "", entity: null },
            /** composable engine key the query runs on (null = compute pushdown) */
            engine: null as string | null,
        },
        payloadGet = () =>
            $U.object.clone(payload, (cloned) => {
                cloned.repository = (cloned.repository as any)?.id;
                cloned.source.entity = (cloned.source.entity as any)?.id;
            }),
        save = () =>
            $U.http
                .query({
                    method: isSaved ? "PUT" : "POST",
                    body: payloadGet(),
                    url: isSaved ? $V.api.endpoints.explorer.document : $V.api.endpoints.explorer.collection,
                    params: isSaved ? { id: entity.id } : {},
                    status: status.save,
                })
                .then((response) => {
                    const query = (response.data || response) as VPTypeExplorer.Query;
                    $U.toast.open({
                        type: "success",
                        // the name as saved (it may have been renamed or filled by Auto in this dialog)
                        message: payload.name + " : " + $L.l106,
                    });
                    entity.id = query.id;
                    entity.name = payload.name;
                    entity.note = payload.note;
                    delete entity._saved;
                    callback?.(entity);
                    $U.dialog.close(attrs);
                }),
        generate = () =>
            $U.http
                .query({
                    url: $V.api.endpoints.explorer.generate,
                    method: "POST",
                    status: status.generate,
                    body: {
                        id: entity?.id,
                        ...payloadGet(),
                        note: undefined,
                    },
                })
                .then((response) => {
                    generated = (response.data || response) as VPTypeExplorer.Query;
                    payload.name = generated.name;
                    payload.note = generated.note as any;
                });
    dialog._screen.size = "tiny";
    $U.object.populate(payload, entity);
    return {
        view: () => {
            const isBusy = attrs._status?.busy || status.save.busy || status.generate.busy;
            return (
                <article>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l269}</h3>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={isBusy} class="vp:sh-record-grid">
                        {/** Source */}
                        {m(EntityProfile, { source: entity.source, profile: { link: false } })}
                        {/** Pinned */}
                        {m(FormToggle, {
                            target: payload,
                            field: "pinned",
                            positive: true,
                            negative: false,
                            title: $L.l270,
                            description: $L.l601,
                        })}
                        {/** Name */}
                        {m(FormInput, { title: $L.l064, target: payload, field: "name" })}
                        {/** Note */}
                        {m(FormTextarea, {
                            title: $L.l069,
                            target: payload,
                            field: "note",
                            className: generated ? "vp:[&_textarea]:sh-text-gradient-linear" : undefined,
                        })}
                    </fieldset>
                    <footer class={isBusy ? "vp:skeleton" : undefined}>
                        {/** Generate */}
                        {$U.auth.can($A.permissions.queryFormGenerate, $A.scopes.explorer, entity) &&
                            m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button disabled={isBusy} class="vp:btn vp:ml-auto" onclick={generate}>
                                        <i
                                            class={
                                                status.generate.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.aiGenerate
                                            }
                                        />
                                        {$L.l209}
                                    </button>
                                ),
                                content: <p class="vp:max-w-40!">{$L.l210}</p>,
                            })}
                        {/** Save */}
                        <button disabled={isBusy} class="vp:btn vp:btn-primary" onclick={save}>
                            <i class={status.save.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                            {$L.l047}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
