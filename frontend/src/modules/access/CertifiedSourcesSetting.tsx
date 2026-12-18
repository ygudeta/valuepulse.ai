import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";

type Mode = "off" | "on" | "choose";
const modeOf = (r: any): Mode => (["on", "choose"].includes((r?.data ?? r)?.mode) ? (r?.data ?? r).mode : "off");

/**
 * Access management → Data access: the company default for PulseIQ "Certified sources only" (GET/PUT
 * /system/certified-sources: off, on for everyone, or let people choose per chat). Only people who administer roles can
 * change it (the server checks it too and audits the change); everyone else doesn't see it.
 */
export const CertifiedSourcesSetting: m.ClosureComponent = () => {
    let value: Mode | null = null,
        busy = false;
    const canChange = () => $U.auth.can($A.permissions.roleUpdate, $A.scopes.roles) && $U.auth.can($A.permissions.governancePage, $A.scopes.governance);
    if (canChange())
        $U.http
            .query<any>({ url: "/system/certified-sources", method: "GET", background: true } as any)
            .then((r: any) => ((value = modeOf(r)), m.redraw()))
            .catch(() => undefined);
    const save = (next: Mode) => {
        busy = true;
        $U.http
            .query<any>({ url: "/system/certified-sources", method: "PUT", body: { mode: next }, background: true } as any)
            .then((r: any) => {
                value = modeOf(r);
                $U.toast.open({ type: "success", message: $L.l6271 });
            })
            .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message || $L.l104 }))
            .finally(() => ((busy = false), m.redraw()));
    };
    return {
        view: () =>
            value && (
                <section data-access-default data-certified-setting>
                    <i class="vp:i-[hugeicons--checkmark-badge-01]" />
                    <div>
                        <h4>{$L.l13790}</h4>
                        <p>{$L.l13799}</p>
                    </div>
                    <select class="vp:select vp:select-sm" aria-label={$L.l13790} disabled={busy} onchange={(e: Event) => save((e.target as HTMLSelectElement).value as Mode)}>
                        <option value="off" selected={value == "off"}>
                            {$L.l13800}
                        </option>
                        <option value="on" selected={value == "on"}>
                            {$L.l13801}
                        </option>
                        <option value="choose" selected={value == "choose"}>
                            {$L.l13802}
                        </option>
                    </select>
                </section>
            ),
    };
};
