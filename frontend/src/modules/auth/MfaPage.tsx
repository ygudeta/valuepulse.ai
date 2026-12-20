import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { AppLogo } from "@elements/AppLogo";

/**
 * Two-step verification at sign-in. The API answers 403 { code: "mfa_required", step } until the browser session
 * passed it; the request helper then brings people here. Steps: enter the authenticator code (or a recovery code),
 * or set up an authenticator (QR code → first code → recovery codes shown once).
 */

export type MfaStatus = {
    policy: "off" | "admins" | "everyone";
    required: boolean;
    enrolled: boolean;
    pending: boolean;
    verified: boolean;
    step?: "verify" | "setup";
    graceUntil?: string;
    recoveryLeft: number;
    method?: string;
};

const RETURN_KEY = "vp_mfa_return";
export const MFA_ROUTE = "/mfa";

const call = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;

export const mfaApi = {
    status: () => call<MfaStatus>("/auth/mfa/status"),
    setup: () => call<{ secret: string; uri: string; issuer: string; account: string }>("/auth/mfa/setup", "POST"),
    confirm: (code: string) => call<{ recoveryCodes: Array<string> }>("/auth/mfa/confirm", "POST", { code }),
    verify: (code: string) => call<{ verified: boolean }>("/auth/mfa/verify", "POST", { code }),
    recover: (code: string) => call<{ verified: boolean; recoveryLeft: number }>("/auth/mfa/recover", "POST", { code }),
    newRecovery: () => call<{ recoveryCodes: Array<string> }>("/auth/mfa/recovery-codes", "POST"),
    remove: (code: string) => call<{ removed: boolean }>("/auth/mfa/remove", "POST", { code }),
};

const reason = (e: any) => e?.response?.message || $L.l104;

/** Called by the request helper when the API says the session needs its second step. */
export const goToMfa = () => {
    if (m.route.get()?.startsWith(MFA_ROUTE)) return;
    try {
        sessionStorage.setItem(RETURN_KEY, m.route.get() || "/");
    } catch {}
    m.route.set(MFA_ROUTE);
};

const leave = () => {
    let to = "/";
    try {
        to = sessionStorage.getItem(RETURN_KEY) || "/";
        sessionStorage.removeItem(RETURN_KEY);
    } catch {}
    // a full load, so everything that was refused while unverified loads again
    window.location.assign(to.startsWith(MFA_ROUTE) ? "/" : to);
};

export const downloadCodes = (codes: Array<string>) => {
    const text = `ValuePulse recovery codes\n${new Date().toLocaleString()}\n\nEach code signs you in once.\n\n${codes.join("\n")}\n`;
    const a = document.createElement("a");
    a.href = URL.createObjectURL(new Blob([text], { type: "text/plain" }));
    a.download = "valuepulse-recovery-codes.txt";
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
};

export const copy = (text: string) =>
    navigator.clipboard?.writeText(text).then(() => $U.toast.open({ type: "success", message: $L.l5506 }));

/** The six-digit code: one real input (typing, paste, one-time-code autofill) over six boxes; submits on the sixth. */
const CodeInput: m.Component<{ value: string; onInput: (v: string) => void; onDone: () => void; recovery?: boolean; error?: boolean }> = {
    oncreate: ({ dom }) => (dom.querySelector("input") as HTMLInputElement | null)?.focus(),
    view: ({ attrs }) => {
        const input = (
            <input
                data-mfa-code
                class={attrs.recovery ? "vp:input" : ""}
                inputmode={attrs.recovery ? "text" : "numeric"}
                autocomplete="one-time-code"
                aria-label={attrs.recovery ? $L.l5467 : $L.l5462}
                maxlength={attrs.recovery ? 11 : 6}
                placeholder={attrs.recovery ? "xxxxx-xxxxx" : ""}
                value={attrs.value}
                oninput={(e: Event) => {
                    const raw = (e.target as HTMLInputElement).value;
                    const v = attrs.recovery ? raw.trim() : raw.replace(/\D/g, "").slice(0, 6);
                    (e.target as HTMLInputElement).value = v;
                    attrs.onInput(v);
                    if (!attrs.recovery && v.length == 6) attrs.onDone();
                }}
                onkeydown={(e: KeyboardEvent) => {
                    // no return value: Mithril cancels the key when a handler returns false
                    if (e.key == "Enter") attrs.onDone();
                }}
            />
        );
        if (attrs.recovery) return <div data-mfa-code-wrap>{input}</div>;
        const at = Math.min(attrs.value.length, 5);
        return (
            <div data-mfa-otp data-error={attrs.error ? "" : undefined}>
                {[0, 1, 2, 3, 4, 5].map((k) => (
                    <span data-box data-filled={attrs.value[k] ? "" : undefined} data-active={k == at ? "" : undefined} data-gap={k == 3 ? "" : undefined}>
                        {attrs.value[k] ?? ""}
                    </span>
                ))}
                {input}
            </div>
        );
    },
};

/** Recovery codes shown once, with copy / download. */
export const RecoveryCodes: m.Component<{ codes: Array<string>; onDone: () => void; doneLabel?: string }> = {
    view: ({ attrs }) => (
        <div data-mfa-recovery>
            <h4>{$L.l5473}</h4>
            <p>{$L.l5474}</p>
            <ol data-codes>
                {attrs.codes.map((c) => (
                    <li>
                        <code>{c}</code>
                    </li>
                ))}
            </ol>
            <div data-mfa-row>
                <button type="button" class="vp:btn vp:btn-sm" onclick={() => copy(attrs.codes.join("\n"))}>
                    <i class="vp:i-[hugeicons--copy-01]" /> {$L.l5475}
                </button>
                <button type="button" class="vp:btn vp:btn-sm" onclick={() => downloadCodes(attrs.codes)}>
                    <i class="vp:i-[hugeicons--download-04]" /> {$L.l5476}
                </button>
            </div>
            <button type="button" class="vp:btn vp:btn-primary" data-mfa-continue onclick={attrs.onDone}>
                {attrs.doneLabel ?? $L.l5477}
            </button>
        </div>
    ),
};

export const MfaPage: m.ClosureComponent = () => {
    let status: MfaStatus | null = null,
        mode: "verify" | "recover" | "setup" | "codes" = "verify",
        setup: { secret: string; uri: string } | null = null,
        qr = "",
        code = "",
        busy = false,
        error = "",
        codes: Array<string> = [];

    const startSetup = async () => {
        mode = "setup";
        error = "";
        try {
            setup = await mfaApi.setup();
            // the QR code library is downloaded only when someone sets up two-step verification
            const QRCode = (await import("qrcode")).default;
            qr = await QRCode.toDataURL(setup.uri, { margin: 1, width: 200, errorCorrectionLevel: "M" });
        } catch (e) {
            error = reason(e);
        }
        m.redraw();
    };

    const load = async () => {
        try {
            status = await mfaApi.status();
        } catch (e: any) {
            error = reason(e);
        }
        const wantSetup = m.route.param("setup") == "1";
        if (status?.verified && !wantSetup) return leave();
        if (status && !status.enrolled && (status.step == "setup" || wantSetup || status.step === undefined)) await startSetup();
        else mode = "verify";
        m.redraw();
    };
    load();

    const submit = async () => {
        if (busy) return;
        const value = code.trim();
        if (mode != "recover" && value.length != 6) return;
        if (mode == "recover" && value.length < 10) return;
        busy = true;
        error = "";
        try {
            if (mode == "setup") {
                codes = (await mfaApi.confirm(value)).recoveryCodes;
                mode = "codes";
            } else if (mode == "recover") {
                await mfaApi.recover(value);
                leave();
            } else {
                await mfaApi.verify(value);
                leave();
            }
        } catch (e) {
            error = reason(e);
            code = "";
        } finally {
            busy = false;
            m.redraw();
        }
    };

    const signOut = () =>
        $U.http
            .query({ url: $V.api.auth.logout, method: "POST", background: true } as any)
            .catch(() => undefined)
            .then(() => window.location.assign($V.routes.list.auth));

    return {
        view: () => (
            <div class="AuthPage" data-mfa-page>
                <a data-brand href={$V.routes.public}>
                    {m(AppLogo, { size: 3.5 })}
                    <b>
                        <strong>{$L.l000[0]}</strong>
                        <span>{$L.l000[1]}</span>
                        <small>{$L.l000[2]}</small>
                    </b>
                </a>
                <div data-mfa-card>
                    {!status && !error ? (
                        <p class="vp:h-24 vp:skeleton" />
                    ) : mode == "codes" ? (
                        m(RecoveryCodes, { codes, onDone: leave })
                    ) : mode == "setup" ? (
                        <div>
                            <span data-mfa-badge>
                                <i class="vp:i-[hugeicons--qr-code]" />
                            </span>
                            <h4>{$L.l5469}</h4>
                            <p>{$L.l5470}</p>
                            {qr ? <img data-mfa-qr src={qr} alt="QR code for your authenticator app" /> : <p data-mfa-qr class="vp:skeleton" />}
                            {setup && (
                                <details data-mfa-key>
                                    <summary>{$L.l5471}</summary>
                                    <code>{setup.secret.replace(/(.{4})/g, "$1 ").trim()}</code>
                                    <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" onclick={() => copy(setup!.secret)}>
                                        <i class="vp:i-[hugeicons--copy-01]" /> {$L.l5472}
                                    </button>
                                </details>
                            )}
                            {m(CodeInput, { value: code, onInput: (v) => (code = v), onDone: submit })}
                            {error && <p data-error>{error}</p>}
                            <button type="button" class="vp:btn vp:btn-primary" disabled={busy || code.length != 6} onclick={submit}>
                                {busy ? <i class="vp:i-[svg-spinners--ring-resize]" /> : $L.l5463}
                            </button>
                            {status?.step !== "setup" && status && !status.enrolled && (
                                <button type="button" class="vp:btn vp:btn-link vp:btn-sm" onclick={leave}>
                                    {$L.l080}
                                </button>
                            )}
                        </div>
                    ) : (
                        <div>
                            <span data-mfa-badge>
                                <i class={mode == "recover" ? "vp:i-[hugeicons--key-01]" : "vp:i-[hugeicons--shield-key]"} />
                            </span>
                            <h4>{mode == "recover" ? $L.l5467 : $L.l5461}</h4>
                            <p>{mode == "recover" ? $L.l5466 : $L.l5462}</p>
                            {m(CodeInput, {
                                value: code,
                                recovery: mode == "recover",
                                error: !!error,
                                onInput: (v) => ((code = v), (error = "")),
                                onDone: submit,
                            })}
                            {error && (
                                <p data-error>
                                    <i class="vp:i-[hugeicons--alert-circle]" /> {error}
                                </p>
                            )}
                            <button
                                type="button"
                                class="vp:btn vp:btn-primary"
                                data-mfa-submit
                                disabled={busy || (mode != "recover" && code.length != 6)}
                                onclick={submit}
                            >
                                {busy ? <i class="vp:i-[svg-spinners--ring-resize]" /> : $L.l5463}
                            </button>
                            <button
                                type="button"
                                class="vp:btn vp:btn-link vp:btn-sm"
                                data-mfa-switch
                                onclick={() => ((mode = mode == "recover" ? "verify" : "recover"), (code = ""), (error = ""))}
                            >
                                {mode == "recover" ? $L.l5465 : $L.l5464}
                            </button>
                        </div>
                    )}
                </div>
                {mode != "codes" && (
                    <div data-mfa-below>
                        {mode == "verify" && (
                            <p>
                                <i class="vp:i-[hugeicons--smart-phone-01]" /> {$L.l5968}
                            </p>
                        )}
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" data-mfa-signout onclick={signOut}>
                            <i class="vp:i-[hugeicons--logout-03]" /> {$L.l5468}
                        </button>
                    </div>
                )}
            </div>
        ),
    };
};

/** Reminder during the grace period: at most once a day per browser (it used to come back every session, over the composer). */
export const mfaReminder = async () => {
    const today = new Date().toISOString().slice(0, 10);
    try {
        if (localStorage.getItem("vp_mfa_reminded") == today) return;
        localStorage.setItem("vp_mfa_reminded", today);
    } catch {}
    try {
        const s = await mfaApi.status();
        if (s.required && !s.enrolled && s.graceUntil)
            $U.toast.open({
                type: "warning",
                corner: true,
                message: $L.l5487.replace("%s", new Date(s.graceUntil).toLocaleDateString(undefined, { month: "short", day: "numeric" })),
            });
    } catch {}
};
