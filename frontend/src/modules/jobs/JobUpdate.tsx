import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FormInput } from "@elements/FormInput";
import { FormTextarea } from "@elements/FormTextarea";
import { EntityProfile } from "@elements/EntityProfile";
import { DialogControls } from "@elements/DialogControls";
import { FormSchedule } from "@elements/FormSchedule";

interface JobUpdate extends VPTypeApp.DialogAttributes {
    entity: VPTypeJobs.JobLight;
    callback?: () => void;
}

export const JobUpdate: m.ClosureComponent<JobUpdate> = ({ attrs }) => {
    const { entity, callback } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        payload = {
            name: "",
            schedule: null,
            /** every schedule (the picker keeps `schedule` as the first, for older readers) */
            schedules: null,
            note: "",
        },
        save = () =>
            $U.http
                .query({
                    body: payload,
                    method: "PUT", //Edit
                    url: $V.api.endpoints.jobs.document, //Edit
                    params: {
                        id: entity.id,
                    },
                    status: attrs._status,
                })
                .then(() => {
                    $U.toast.open({
                        type: "success",
                        message: payload.name + " : " + $L.l106,
                    });
                    $U.dialog.close(attrs);
                    callback?.();
                });
    dialog._screen.size = "tiny";
    $U.object.populate(payload, entity);
    return {
        view: () => {
            const isBusy = attrs._status?.busy;
            return (
                <article>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l645}</h3>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={isBusy} class="vp:sh-record-grid">
                        {/** Source */}
                        {m(EntityProfile, { source: entity.source, profile: { link: false } })}
                        {/** Name */}
                        {m(FormInput, { title: $L.l064, target: payload, field: "name" })}
                        {/** Schedule */}
                        {m(FormSchedule, { title: $L.l333, target: payload, field: "schedule" })}
                        {/** Note */}
                        {m(FormTextarea, {
                            title: $L.l069,
                            target: payload,
                            field: "note",
                        })}
                    </fieldset>
                    <footer class={isBusy ? "vp:skeleton" : undefined}>
                        {/** Save */}
                        <button disabled={isBusy} class="vp:btn vp:ml-auto vp:btn-primary" onclick={save}>
                            <i class={isBusy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                            {$L.l047}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
