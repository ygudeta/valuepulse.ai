import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";
import { mfaApi, RecoveryCodes, type MfaStatus } from "@modules/auth/MfaPage";

/** Profile → Sign-in security: your two-step verification (set up, new recovery codes, move to a new phone). */
export const MfaSettings: m.ClosureComponent<VPTypeApp.DialogAttributes> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    let status: MfaStatus | null = null,
        codes: Array<string> = [],
        moving = false,
        code = "",
        busy = false,
        error = "";
    dialog._screen.size = "tiny";
    const load = () =>
        mfaApi
            .status()
            .then((s) => (status = s))
            .catch((e) => (error = e?.response?.message || $L.l104))
            .finally(m.redraw);
    load();
    const run = async (fn: () => Promise<void>) => {
        busy = true;
        error = "";
        try {
            await fn();
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        } finally {
            busy = false;
            m.redraw();
        }
    };
    const toSetup = () => ($U.dialog.close(attrs), m.route.set("/mfa", { setup: "1" }));
    return {
        view: () => (
            <article class="MfaSettings" data-mfa-settings>
                <header>
                    <div>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l5460}</h3>
                        <p class="vp:text-xs vp:opacity-80">{$L.l5503}</p>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                {!status ? (
                    <p class="vp:h-20 vp:skeleton" />
                ) : codes.length ? (
                    m(RecoveryCodes, { codes, onDone: () => ((codes = []), load()), doneLabel: "OK" })
                ) : (
                    <div data-mfa-state>
                        <p data-mfa-badge data-on={status.enrolled ? "true" : "false"}>
                            <i class={status.enrolled ? "vp:i-[hugeicons--security-lock]" : "vp:i-[hugeicons--shield-01]"} />
                            <b>{status.enrolled ? $L.l5478 : $L.l5479}</b>
                        </p>
                        {status.enrolled ? (
                            <>
                                <p>
                                    {$L.l5480} {status.recoveryLeft} {$L.l5486}.
                                </p>
                                {moving ? (
                                    <div data-mfa-move>
                                        <p>{$L.l5484}</p>
                                        <input
                                            class="vp:input"
                                            inputmode="numeric"
                                            autocomplete="one-time-code"
                                            maxlength={6}
                                            placeholder="000000"
                                            value={code}
                                            oninput={(e: Event) => (code = (e.target as HTMLInputElement).value.replace(/\D/g, ""))}
                                        />
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-sm vp:btn-error"
                                            disabled={busy || code.length != 6}
                                            onclick={() => run(async () => (await mfaApi.remove(code), toSetup()))}
                                        >
                                            {$L.l5485}
                                        </button>
                                    </div>
                                ) : (
                                    <div data-mfa-row>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-sm"
                                            disabled={busy}
                                            onclick={() => run(async () => void (codes = (await mfaApi.newRecovery()).recoveryCodes))}
                                        >
                                            <i class="vp:i-[hugeicons--key-01]" /> {$L.l5482}
                                        </button>
                                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => (moving = true)}>
                                            <i class="vp:i-[hugeicons--smart-phone-01]" /> {$L.l5483}
                                        </button>
                                    </div>
                                )}
                            </>
                        ) : (
                            <>
                                {status.graceUntil && (
                                    <p>
                                        {$L.l5487.replace(
                                            "%s",
                                            new Date(status.graceUntil).toLocaleDateString(undefined, { month: "short", day: "numeric" }),
                                        )}
                                    </p>
                                )}
                                <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={toSetup}>
                                    {$L.l5481}
                                </button>
                            </>
                        )}
                        {error && <p data-error>{error}</p>}
                    </div>
                )}
            </article>
        ),
    };
};
