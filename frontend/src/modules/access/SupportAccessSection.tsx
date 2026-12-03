import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

/**
 * Access management → Support access: the organisation's administrators let the provider in for a limited time
 * (1 hour – 7 days), revoke at any moment, and see every grant and visit.
 */

type Grant = { id: string; grantedAt: string; expiresAt: string; revokedAt?: string; note?: string; grantedBy?: string; revokedBy?: string; state: string };
type Status = {
    active?: { expiresAt: string; note?: string; grantedBy?: string };
    grants: Array<Grant>;
    visits: Array<{ at: string; action: string; detail?: string }>;
    options: Array<number>;
    inVisit: boolean;
};

const api = (path: string, init?: RequestInit) =>
    fetch(`${$V.api.endpoints.root}${path}`, { credentials: "include", headers: { "Content-Type": "application/json" }, ...init }).then(async (r) => {
        const body = await r.json().catch(() => null);
        if (!r.ok) throw new Error(body?.message || String(r.status));
        return body;
    });
const when = (s?: string) => (s ? utc(s).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" }) : "");
/** The API sends UTC times without a zone (timestamp columns); read them as UTC. */
const utc = (s: string) => new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(s) ? s : s + "Z");
const hoursLabel = (h: number) => (h == 1 ? $L.l5670 : h == 24 ? $L.l5671 : h == 72 ? $L.l5672 : h == 168 ? $L.l5673 : `${h} h`);

export const SupportAccessSection: m.ClosureComponent = () => {
    let s: Status | null = null,
        hours = 24,
        note = "",
        busy = false,
        error = "";
    const load = async () => {
        try {
            s = await api("/access/support");
        } catch (e: any) {
            error = e.message;
        }
        m.redraw();
    };
    const act = async (path: string, body?: any) => {
        busy = true;
        error = "";
        try {
            await api(path, { method: "POST", body: body ? JSON.stringify(body) : undefined });
            note = "";
            await load();
        } catch (e: any) {
            error = e.message;
            $U.toast.open({ type: "error", message: e.message });
        }
        busy = false;
        m.redraw();
    };
    load();
    return {
        view: () => (
            <section data-support-access>
                <header>
                    <h2>{$L.l5664}</h2>
                    <p>{$L.l5665}</p>
                </header>
                {s && (
                    <div data-support-state data-on={!!s.active}>
                        <i class={s.active ? "vp:i-[hugeicons--door-01]" : "vp:i-[hugeicons--lock-key]"} />
                        <div>
                            <b>{s.active ? $L.l5666.replace("%s", when(s.active.expiresAt)) : $L.l5667}</b>
                            {s.active?.grantedBy && <small>{$L.l5678.replace("%s", s.active.grantedBy)}</small>}
                            {s.active?.note && <small>“{s.active.note}”</small>}
                        </div>
                        {s.active && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-error vp:btn-outline" disabled={busy} onclick={() => act("/access/support/revoke")} data-revoke>
                                {$L.l5669}
                            </button>
                        )}
                    </div>
                )}
                {s && !s.inVisit && (
                    <div data-support-grant>
                        <div data-durations>
                            {s.options.map((h) => (
                                <button type="button" data-active={hours == h} onclick={() => (hours = h)}>
                                    {hoursLabel(h)}
                                </button>
                            ))}
                        </div>
                        <input placeholder={$L.l5674} value={note} oninput={(e: Event) => (note = (e.target as HTMLInputElement).value)} />
                        <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" disabled={busy} onclick={() => act("/access/support/grant", { hours, note })} data-grant>
                            {$L.l5668}
                        </button>
                    </div>
                )}
                {s?.inVisit && <p data-support-note>{$L.l5694}</p>}
                {error && <p data-support-error>{error}</p>}
                {s && (
                    <div data-support-lists>
                        <div>
                            <h3>{$L.l5676}</h3>
                            {!s.visits.length && <p data-support-note>{$L.l5677}</p>}
                            <ul>
                                {s.visits.map((v) => (
                                    <li>
                                        <b>{v.action == "support.enter" ? $L.l5692 : $L.l5693}</b> <span>{when(v.at)}</span>
                                        {v.detail && <small>{v.detail}</small>}
                                    </li>
                                ))}
                            </ul>
                        </div>
                        <div>
                            <h3>{$L.l5675}</h3>
                            <ul>
                                {s.grants.map((g) => (
                                    <li>
                                        <b data-state={g.state}>
                                            {g.state == "active" ? $L.l5680 : g.state == "expired" ? $L.l5681 : $L.l5682}
                                        </b>{" "}
                                        <span>
                                            {when(g.grantedAt)} → {when(g.revokedAt ?? g.expiresAt)}
                                        </span>
                                        <small>
                                            {g.grantedBy && $L.l5678.replace("%s", g.grantedBy)}
                                            {g.revokedBy && ` · ${$L.l5679.replace("%s", g.revokedBy)}`}
                                            {g.note && ` · “${g.note}”`}
                                        </small>
                                    </li>
                                ))}
                            </ul>
                        </div>
                    </div>
                )}
            </section>
        ),
    };
};

/** The banner shown during a provider support visit, with the way back. */
let visit: { active: boolean; company?: string; until?: string; reason?: string } | null = null,
    asked = false;
export const SupportVisitBanner: m.Component = {
    oninit: () => {
        if (asked) return;
        asked = true;
        fetch(`${$V.api.endpoints.root}/support/session`, { credentials: "include" })
            .then((r) => (r.ok ? r.json() : null))
            .then((v) => ((visit = v), m.redraw()))
            .catch(() => {});
    },
    view: () =>
        visit?.active ? (
            <div data-support-banner>
                <i class="vp:i-[hugeicons--customer-support]" />
                <span>
                    {$L.l5683.replace("%s", visit.company ?? "").replace("%s", utc(visit.until!).toLocaleTimeString(undefined, { hour: "2-digit", minute: "2-digit" }))}
                    {visit.reason && (
                        <small>
                            {" "}
                            {$L.l5685} {visit.reason}
                        </small>
                    )}
                </span>
                <button
                    type="button"
                    onclick={async () => {
                        await fetch(`${$V.api.endpoints.root}/support/exit`, { method: "POST", credentials: "include" }).catch(() => {});
                        window.location.assign("/bo/companies");
                    }}
                >
                    {$L.l5684}
                </button>
            </div>
        ) : null,
};
