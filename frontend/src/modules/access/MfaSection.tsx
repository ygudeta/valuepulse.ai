import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DirectoryCard } from "@modules/access/EntraDirectory";

/** Access management → Sign-in security: who must use two-step verification, the grace period, and everyone's status. */

type Row = {
    id: string;
    name: string;
    email: string;
    status: string;
    mfa: "on" | "pending" | "off";
    confirmedAt?: string;
    lastUsedAt?: string;
    recoveryLeft: number;
};
type Overview = {
    policy: "off" | "admins" | "everyone";
    graceDays: number;
    since?: string;
    updatedBy?: string;
    canEdit: boolean;
    canReset: boolean;
    users: Array<Row>;
};

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;
const fmt = (s?: string) =>
    s ? new Date(s).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" }) : "—";

type OrgSignIn = {
    tenants: Array<string>;
    domains: Array<string>;
    autoJoin: boolean;
    canEdit: boolean;
    operatorMode: boolean;
    current: { provider?: string; tenant?: string; domain?: string };
};

/** Trusted Microsoft tenants and Google Workspace domains, and auto-join (as New member). */
const OrgSignInCard: m.ClosureComponent = () => {
    let data: OrgSignIn | null = null,
        busy = false,
        error = "",
        manual = "";
    const run = async (fn: () => Promise<OrgSignIn>) => {
        busy = true;
        error = "";
        try {
            data = await fn();
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        } finally {
            busy = false;
            m.redraw();
        }
    };
    run(() => api<OrgSignIn>("/access/signin"));
    const list = (kind: "tenants" | "domains", items: Array<string>) => (
        <ul data-org-list>
            {items.length ? (
                items.map((v) => (
                    <li>
                        <code>{v}</code>
                        {data?.canEdit && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                title={$L.l5519}
                                disabled={busy}
                                onclick={() =>
                                    run(() =>
                                        api<OrgSignIn>(`/access/signin/${kind}/${encodeURIComponent(v)}`, "DELETE"),
                                    )
                                }
                            >
                                <i class="vp:i-[hugeicons--cancel-01]" />
                            </button>
                        )}
                    </li>
                ))
            ) : (
                <li data-empty>{$L.l5520}</li>
            )}
        </ul>
    );
    return {
        view: () =>
            // a failed load shows why, not a skeleton forever
            !data && error ? (
                <p data-error>{error}</p>
            ) : !data ? (
                <p class="vp:h-24 vp:skeleton" />
            ) : (
                <section data-org-signin>
                    <h3>{$L.l5507}</h3>
                    <p data-explain>{$L.l5508}</p>
                    {error && <p data-error>{error}</p>}
                    <div data-org-grid>
                        <div>
                            <h4>
                                <i class="vp:i-[logos--microsoft-icon]" /> {$L.l5509}
                            </h4>
                            {list("tenants", data.tenants)}
                            {data.canEdit &&
                                (data.current.tenant ? (
                                    !data.tenants.includes(data.current.tenant) && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-sm"
                                            disabled={busy}
                                            onclick={() =>
                                                run(() => api<OrgSignIn>("/access/signin/tenants", "POST", {}))
                                            }
                                        >
                                            {$L.l5511} <small>({data.current.tenant.slice(0, 8)}…)</small>
                                        </button>
                                    )
                                ) : (
                                    <small data-hint>{$L.l5513}</small>
                                ))}
                        </div>
                        <div>
                            <h4>
                                <i class="vp:i-[logos--google-icon]" /> {$L.l5510}
                            </h4>
                            {list("domains", data.domains)}
                            {data.canEdit &&
                                (data.current.domain ? (
                                    !data.domains.includes(data.current.domain) && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-sm"
                                            disabled={busy}
                                            onclick={() =>
                                                run(() => api<OrgSignIn>("/access/signin/domains", "POST", {}))
                                            }
                                        >
                                            {$L.l5512} <small>({data.current.domain})</small>
                                        </button>
                                    )
                                ) : (
                                    <small data-hint>{$L.l5514}</small>
                                ))}
                        </div>
                    </div>
                    {data.operatorMode && data.canEdit && (
                        <div data-org-manual>
                            <input
                                class="vp:input vp:input-sm"
                                placeholder={$L.l5517}
                                value={manual}
                                oninput={(e: Event) => (manual = (e.target as HTMLInputElement).value.trim())}
                            />
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm"
                                disabled={busy || !manual}
                                onclick={() =>
                                    run(() =>
                                        api<OrgSignIn>(
                                            /^[0-9a-f-]{36}$/i.test(manual)
                                                ? "/access/signin/tenants"
                                                : "/access/signin/domains",
                                            "POST",
                                            { value: manual },
                                        ),
                                    ).then(() => (error ? undefined : (manual = "")))
                                }
                            >
                                {$L.l5518}
                            </button>
                        </div>
                    )}
                    <label data-org-autojoin>
                        <input
                            type="checkbox"
                            class="vp:toggle vp:toggle-sm"
                            checked={data.autoJoin}
                            disabled={!data.canEdit || busy}
                            onchange={(e: Event) =>
                                run(() =>
                                    api<OrgSignIn>("/access/signin/autojoin", "PUT", {
                                        autoJoin: (e.target as HTMLInputElement).checked,
                                    }),
                                )
                            }
                        />
                        <span>
                            <b>{$L.l5515}</b>
                            <small>{$L.l5516}</small>
                        </span>
                    </label>
                </section>
            ),
    };
};

export const MfaSection: m.ClosureComponent = () => {
    let data: Overview | null = null,
        policy: Overview["policy"] = "everyone",
        grace = 7,
        busy = false,
        error = "",
        filter = "";
    const load = () =>
        api<Overview>("/access/mfa")
            .then((r) => ((data = r), (policy = r.policy), (grace = r.graceDays)))
            .catch((e) => (error = e?.response?.message || $L.l104))
            .finally(m.redraw);
    load();
    const save = async () => {
        busy = true;
        error = "";
        try {
            await api("/access/mfa/policy", "PUT", { policy, graceDays: grace });
            $U.toast.open({ type: "success", message: $L.l5504 });
            await load();
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        } finally {
            busy = false;
            m.redraw();
        }
    };
    const reset = async (u: Row) => {
        if (!confirm($L.l5502.replace("%s", u.name))) return;
        try {
            await api(`/access/users/${u.id}/mfa`, "DELETE");
            await load();
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 });
        }
    };
    const options: Array<[Overview["policy"], string, string]> = [
        ["everyone", $L.l5489, $L.l5490],
        ["admins", $L.l5491, $L.l5492],
        ["off", $L.l5493, $L.l5494],
    ];
    const chip = (s: Row["mfa"]) => (
        <span data-mfa-chip={s}>
            <i class={s == "on" ? "vp:i-[hugeicons--security-lock]" : "vp:i-[hugeicons--shield-01]"} />
            {s == "on" ? $L.l5497 : s == "pending" ? $L.l5498 : $L.l5499}
        </span>
    );
    return {
        view: () => {
            const dirty = !!data && (policy != data.policy || grace != data.graceDays),
                rows = (data?.users ?? []).filter(
                    (u) => !filter || `${u.name} ${u.email}`.toLowerCase().includes(filter.toLowerCase()),
                ),
                on = (data?.users ?? []).filter((u) => u.mfa == "on").length;
            // without access the page explains itself instead of showing defaults and loaders that never finish
            if (!data && error)
                return (
                    <div data-section data-mfa-section>
                        <header data-section-head>
                            <h2>{$L.l5460}</h2>
                        </header>
                        <p data-error>{error}</p>
                    </div>
                );
            return (
                <div data-section data-mfa-section>
                    <header data-section-head>
                        <h2>{$L.l5460}</h2>
                    </header>
                    <p data-explain>{$L.l5505}</p>
                    {error && <p data-error>{error}</p>}
                    <fieldset data-mfa-policy disabled={!data?.canEdit || busy}>
                        <legend>{$L.l5488}</legend>
                        {options.map(([k, label, text]) => (
                            <label data-mfa-option aria-checked={policy == k ? "true" : "false"}>
                                <input
                                    type="radio"
                                    name="mfa-policy"
                                    checked={policy == k}
                                    onchange={() => (policy = k)}
                                />
                                <span>
                                    <b>{label}</b>
                                    <small>{text}</small>
                                </span>
                            </label>
                        ))}
                        <label data-mfa-grace>
                            <span>
                                <b>{$L.l5495}</b>
                                <small>{$L.l5496}</small>
                            </span>
                            <input
                                type="number"
                                class="vp:input vp:input-sm"
                                min="0"
                                max="90"
                                value={grace}
                                disabled={policy == "off"}
                                oninput={(e: Event) =>
                                    (grace = Math.max(
                                        0,
                                        Math.min(90, Number((e.target as HTMLInputElement).value) || 0),
                                    ))
                                }
                            />
                        </label>
                        {data?.canEdit && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-primary vp:btn-sm"
                                disabled={!dirty || busy}
                                onclick={save}
                            >
                                {$L.l047}
                            </button>
                        )}
                    </fieldset>
                    {m(OrgSignInCard)}
                    {m(DirectoryCard, { source: "entra" })}
                    {m(DirectoryCard, { source: "google" })}
                    <div data-mfa-people-head>
                        <h3>
                            {$L.l037} · {on}/{data?.users.length ?? 0} {$L.l5497.toLowerCase()}
                        </h3>
                        <input
                            class="vp:input vp:input-sm"
                            placeholder={$L.l064}
                            value={filter}
                            oninput={(e: Event) => (filter = (e.target as HTMLInputElement).value)}
                        />
                    </div>
                    <table data-am-table>
                        <thead>
                            <tr>
                                <th>{$L.l064}</th>
                                <th>{$L.l5503}</th>
                                <th>{$L.l5500}</th>
                                <th>{$L.l5467}</th>
                                <th />
                            </tr>
                        </thead>
                        <tbody>
                            {!data
                                ? [1, 2, 3].map(() => (
                                      <tr>
                                          <td colspan="5">
                                              <p class="vp:h-6 vp:skeleton" />
                                          </td>
                                      </tr>
                                  ))
                                : rows.map((u) => (
                                      <tr>
                                          <td>
                                              <b>{u.name}</b>
                                              <small>{u.email}</small>
                                          </td>
                                          <td>{chip(u.mfa)}</td>
                                          <td>{fmt(u.lastUsedAt)}</td>
                                          <td>{u.mfa == "on" ? u.recoveryLeft : "—"}</td>
                                          <td>
                                              {data!.canReset && u.mfa != "off" && (
                                                  <button
                                                      type="button"
                                                      class="vp:btn vp:btn-ghost vp:btn-xs"
                                                      data-mfa-reset
                                                      onclick={() => reset(u)}
                                                  >
                                                      {$L.l5501}
                                                  </button>
                                              )}
                                          </td>
                                      </tr>
                                  ))}
                        </tbody>
                    </table>
                </div>
            );
        },
    };
};
