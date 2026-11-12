import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { FormImage } from "@elements/FormImage";
import { FormInput } from "@elements/FormInput";
import { DialogControls } from "@elements/DialogControls";

export const UserAccount: m.ClosureComponent<VPTypeApp.DialogAttributes> = ({ attrs }) => {
    const saveStatus = { busy: false },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        userState = $U.http.document<VPTypeUsers.UserFull>({
            path: $V.api.endpoints.users.me,
            status: attrs._status,
        }),
        payload = { name: "", image: null },
        save = () =>
            $U.http
                .query({
                    method: "PUT",
                    body: $U.object.clone(payload, (cloned: any) => {
                        cloned.department = cloned?.department?.id;
                        cloned?.image?.startsWith?.("http") && (cloned.image = null);
                    }),
                    url: $V.api.endpoints.users.me,
                    status: saveStatus,
                })
                .then(() => {
                    $U.toast.open({ type: "success", message: payload.name + " : " + $L.l106 });
                    $U.auth.getAndSetUser();
                    $U.dialog.close(attrs);
                });
    dialog._screen.size = "tiny";
    userState.get().then((response) => $U.object.populate(payload, response));
    return {
        view: () => {
            const isBusy = attrs._status?.busy || saveStatus.busy;
            return (
                <article class={`UserAccount ${userState.loading ? "vp:skeleton" : ""}`.trim()}>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l025}</h3>
                            {<p class="vp:text-xs vp:opacity-80">{$V.user.me.name}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {userState.touched && !userState.data ? (
                        m(NoData, { state: userState, className: "vp:pt-8" })
                    ) : (
                        <>
                            <fieldset disabled={isBusy} class="vp:sh-record-grid">
                                {m(FormImage, {
                                    target: payload,
                                    field: "image",
                                    title: $L.l134,
                                    edit: true,
                                    className: "vp:grid! vp:[&_figure]:mx-auto!",
                                })}
                                {m(FormInput, { title: $L.l064, target: payload, field: "name", required: true })}
                                <div class="FormControl">
                                    <span>{$L.l035}:</span>
                                    <b>{$V.user.me.company.name}</b>
                                </div>
                                <div class="FormControl">
                                    <span>{$L.l094}:</span>
                                    <b>{$V.user.me.department?.name}</b>
                                </div>
                                <div class="FormControl">
                                    <span>{$L.l093}:</span>
                                    <b>{$V.user.me.role?.name}</b>
                                </div>
                                <div class="FormControl">
                                    <span>{$L.l066}:</span>
                                    <b>{$V.user.me.email}</b>
                                </div>
                            </fieldset>
                            <footer class={isBusy ? "vp:skeleton" : undefined}>
                                <button disabled={isBusy} class="vp:btn vp:ml-auto vp:btn-primary" onclick={save}>
                                    <i class={saveStatus.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                    {$L.l047}
                                </button>
                            </footer>
                        </>
                    )}
                </article>
            );
        },
    };
};
