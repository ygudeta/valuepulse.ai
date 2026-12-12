import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

/** What one agent did, newest first, grouped by day. The same events (and permission) as the Audit log. */

type Item = { id: number; at: string; summary: string; result: "success" | "denied" | "failed" };

export const resultLabel = (r: string) => (r == "success" ? $L.l5553 : r == "failed" ? $L.l6906 : $L.l5554);

export const AgentActivity: m.ClosureComponent<{ agentId: string }> = ({ attrs }) => {
    let items: Array<Item> = [],
        total = 0,
        loading = true,
        error = "";
    const load = async () => {
        loading = true;
        error = "";
        try {
            const r = (await $U.http.query<any>({
                url: `/audit/log?UserId=${encodeURIComponent(attrs.agentId)}&Skip=${items.length}&Limit=20`,
                method: "GET",
                background: true,
            } as any)) as { total: number; events: Array<Item> };
            items = items.concat(r.events);
            total = r.total;
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        } finally {
            loading = false;
            m.redraw();
        }
    };
    load();
    const dayOf = (s: string) => new Date(s).toLocaleDateString(undefined, { weekday: "short", month: "short", day: "numeric", year: "numeric" });
    return {
        view: () => (
            <section data-agent-activity aria-label={$L.l6907}>
                <header>
                    <h4>{$L.l6907}</h4>
                    <button type="button" class="vp:btn vp:btn-xs" onclick={() => m.route.set(`/access/audit?actor=agent&who=${encodeURIComponent(attrs.agentId)}`)}>
                        {$L.l6909}
                    </button>
                </header>
                {error && <p data-error>{error}</p>}
                {!loading && !error && !items.length && <p data-empty>{$L.l6908}</p>}
                {[...new Set(items.map((i) => dayOf(i.at)))].map((day) => [
                    <h5>{day}</h5>,
                    <ul>
                        {items
                            .filter((i) => dayOf(i.at) == day)
                            .map((i) => (
                                <li data-result={i.result}>
                                    <time datetime={i.at}>{new Date(i.at).toLocaleTimeString(undefined, { hour: "2-digit", minute: "2-digit", second: "2-digit" })}</time>
                                    <span>{i.summary}</span>
                                    <span data-outcome={i.result}>{resultLabel(i.result)}</span>
                                </li>
                            ))}
                    </ul>,
                ])}
                {loading && <p class="vp:h-6 vp:skeleton" />}
                {items.length < total && (
                    <button type="button" class="vp:btn vp:btn-sm" disabled={loading} onclick={load}>
                        {$L.l5564}
                    </button>
                )}
            </section>
        ),
    };
};
