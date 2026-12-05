import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";

/**
 * Access management → Data access: the company's default General access for new data products
 * (GET/PUT /governance/settings accessDefault: "open" → Company, "closed" → Restricted). Reading needs the governance
 * page permission; changing it also needs role administration (the server checks both and audits the change).
 * Shown only to people who can read it.
 */
export const AccessDefaultSetting: m.ClosureComponent = () => {
    let value: "open" | "closed" | null = null,
        busy = false;
    // the server answers 403 without the governance page permission: don't ask (a console error for limited users)
    if ($U.auth.can($A.permissions.governancePage, $A.scopes.governance))
        $U.http
            .query<any>({ url: "/governance/settings", method: "GET", background: true } as any)
            .then((r: any) => ((value = (r?.data ?? r)?.accessDefault == "closed" ? "closed" : "open"), m.redraw()))
            .catch(() => undefined); // no governance permission: nothing to show
    const save = (next: "open" | "closed") => {
        busy = true;
        $U.http
            .query<any>({
                url: "/governance/settings",
                method: "PUT",
                body: { accessDefault: next },
                background: true,
            } as any)
            .then((r: any) => {
                value = (r?.data ?? r)?.accessDefault == "closed" ? "closed" : "open";
                $U.toast.open({ type: "success", message: $L.l6271 });
            })
            .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message || $L.l104 }))
            .finally(() => ((busy = false), m.redraw()));
    };
    return {
        view: () =>
            value && (
                <section data-access-default>
                    <i class={value == "closed" ? "vp:i-[hugeicons--lock]" : "vp:i-[hugeicons--building-03]"} />
                    <div>
                        <h4>{$L.l6268}</h4>
                        <p>{$L.l6269}</p>
                    </div>
                    <select
                        class="vp:select vp:select-sm"
                        aria-label={$L.l6268}
                        disabled={busy || !$U.auth.can($A.permissions.roleUpdate, $A.scopes.roles)}
                        onchange={(e: Event) => save((e.target as HTMLSelectElement).value as "open" | "closed")}
                    >
                        <option value="open" selected={value == "open"}>
                            {$L.l6251}
                        </option>
                        <option value="closed" selected={value == "closed"}>
                            {$L.l960}
                        </option>
                    </select>
                </section>
            ),
    };
};
