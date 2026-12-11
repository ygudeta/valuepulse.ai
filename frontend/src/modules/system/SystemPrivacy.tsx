import m from "mithril";
import * as Marked from "marked";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { DialogControls } from "@elements/DialogControls";
import { FloatingPopper } from "@elements/FloatingPopper";
import { SkeletonRecord } from "@elements/SkeletonRecord";

export const SystemPrivacy: m.ClosureComponent<VPTypeApp.DialogAttributes> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        privacyState = $U.http.document<VPTypeSystem.SystemPrivacy>({
            path: $V.api.endpoints.system.privacy,
            status: attrs._status,
        });
    dialog._screen.size = "small";
    dialog._screen.controls = true;
    privacyState.get();
    return {
        view: () => {
            const privacy = privacyState.data;
            return (
                <article class={`SystemPrivacy ${dialog._screen.max ? "" : "vp:max-h-[min(70vh,50rem)]"}`.trim()}>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l690}</h3>
                        </div>
                        <div class="vp:mb-auto vp:flex vp:items-center vp:gap-2">
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        class="vp:btn vp:btn-square vp:btn-sm"
                                        disabled={!privacy}
                                        onclick={(event: Event) =>
                                            $U.export.print(
                                                (event.target as HTMLButtonElement)
                                                    .closest("article")
                                                    ?.querySelector("[data-privacy-rendered]"),
                                                `${$L.l690} - ${Date.now()}`,
                                            )
                                        }
                                    >
                                        <i class={$A.icons.ui.printer} />
                                    </button>
                                ),
                                content: $L.l503,
                            })}
                            {m(DialogControls, { dialog: attrs, join: true })}
                        </div>
                    </header>
                    {!privacyState.touched ? (
                        m(SkeletonRecord, { variant: true, className: "vp:pb-0" })
                    ) : !privacy ? (
                        m(NoData, { state: privacyState, className: "vp:pt-8" })
                    ) : (
                        <div class="vp:sh-prose vp:p-5" data-privacy-rendered>
                            {m.trust(Marked.parse(privacy.policy, { async: false }))}
                        </div>
                    )}
                </article>
            );
        },
    };
};
