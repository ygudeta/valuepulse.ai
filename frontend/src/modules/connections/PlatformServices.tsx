import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";

type Service = {
    id: string;
    name: string;
    role: string;
    product?: string;
    endpoint?: string;
    status: "running" | "unreachable" | "not_configured" | "configured";
    version?: string;
    detail?: string;
    ms?: number;
    location?: string;
    manage?: string;
};
type Group = { id: string; name: string; description: string; services: Array<Service> };

const GROUP_ICON: Record<string, string> = {
    core: "vp:i-[hugeicons--database-01]",
    decisioniq: "vp:i-[hugeicons--calculator-01]",
    collabiq: "vp:i-[hugeicons--user-group]",
    workiq: "vp:i-[hugeicons--folder-02]",
    ai: "vp:i-[hugeicons--ai-brain-01]",
};
const SERVICE_ICON: Record<string, string> = {
    postgres: "vp:i-[hugeicons--database]",
    hangfire: "vp:i-[hugeicons--clock-01]",
    arango: "vp:i-[hugeicons--hierarchy-square-02]",
    qdrant: "vp:i-[hugeicons--search-visual]",
    sqlglot: "vp:i-[hugeicons--source-code]",
    airflow: "vp:i-[hugeicons--workflow-square-01]",
    decisioniq: "vp:i-[hugeicons--package]",
    solvers: "vp:i-[hugeicons--calculator-01]",
    smtp: "vp:i-[hugeicons--mail-send-01]",
    imap: "vp:i-[hugeicons--mail-01]",
    caldav: "vp:i-[hugeicons--calendar-03]",
    meet: "vp:i-[hugeicons--video-01]",
    webmail: "vp:i-[hugeicons--mail-open-01]",
    maildomain: "vp:i-[hugeicons--at]",
    "workiq-storage": "vp:i-[hugeicons--cloud]",
    "workiq-index": "vp:i-[hugeicons--search-visual]",
    "ai-orchestrator": "vp:i-[hugeicons--ai-network]",
    "azure-openai": "vp:i-[hugeicons--ai-cloud]",
};

/**
 * The servers the platform itself runs on, on the Connections page: grouped by module (core, DecisionIQ, CollabIQ,
 * WorkIQ, PulseIQ & AI), each checked live: address, whether it answers, version, where it runs. No credentials.
 */
export const PlatformServices: m.ClosureComponent = () => {
    let groups: Array<Group> | null = null,
        checkedAt = "",
        loading = false,
        error = "";
    const load = () => {
        loading = true;
        $U.http
            .query({ url: "/platform/services", background: true } as any)
            .then((r: any) => {
                const d = r?.data ?? r;
                groups = d.groups;
                checkedAt = d.checkedAt;
                error = "";
            })
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(() => ((loading = false), m.redraw()));
    };
    load();
    const label = (s: Service["status"]) =>
        s == "running" ? $L.l4236 : s == "unreachable" ? $L.l4237 : s == "configured" ? $L.l4238 : $L.l4239;
    return {
        view: () => {
            const all = (groups ?? []).flatMap((g) => g.services),
                down = all.filter((s) => s.status == "unreachable").length;
            return (
                <section class="PlatformServices">
                    <div class="vp:sh-page-header">
                        <b data-pageheader-title>
                            <i class="vp:i-[hugeicons--server-stack-01]" />
                            {$L.l4240}
                        </b>
                        <div data-pageheader-tools>
                            {checkedAt && <small data-checked>{$L.l4241.replace("%t%", new Date(checkedAt).toLocaleTimeString())}</small>}
                            <button type="button" class="vp:btn vp:btn-sm" disabled={loading} onclick={load}>
                                <i class={loading ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--refresh]"} />
                                {$L.l4242}
                            </button>
                        </div>
                    </div>
                    <p data-intro>
                        {$L.l4243}
                        {groups && (
                            <span data-summary data-down={down ? "" : undefined}>
                                {down ? $L.l4244.replace("%n%", String(down)).replace("%t%", String(all.length)) : $L.l4245.replace("%t%", String(all.length))}
                            </span>
                        )}
                    </p>
                    {error && <div class="vp:alert vp:alert-error vp:text-sm">{error}</div>}
                    {!groups && !error ? (
                        <p class="vp:h-40 vp:skeleton vp:rounded-box" />
                    ) : (
                        <div data-groups>
                            {(groups ?? []).map((g) => (
                                <article data-group={g.id}>
                                    <header>
                                        <span data-group-icon>
                                            <i class={GROUP_ICON[g.id] ?? "vp:i-[hugeicons--server-stack-01]"} />
                                        </span>
                                        <div>
                                            <b>{g.name}</b>
                                            <small>{g.description}</small>
                                        </div>
                                        <span data-count>
                                            {g.services.filter((s) => s.status == "running").length}/{g.services.length}
                                        </span>
                                    </header>
                                    <ul>
                                        {g.services.map((s) => (
                                            <li data-status={s.status}>
                                                <i data-svc-icon class={SERVICE_ICON[s.id] ?? (s.id.startsWith("engine:") ? "vp:i-[hugeicons--cpu]" : "vp:i-[hugeicons--server-stack-01]")} />
                                                <div data-svc>
                                                    <p>
                                                        <b>{s.name}</b>
                                                        {s.product && <small data-product>{s.product}</small>}
                                                    </p>
                                                    <small data-role>{s.role}</small>
                                                    {s.endpoint && (
                                                        <code data-endpoint title={s.endpoint}>
                                                            {s.endpoint}
                                                        </code>
                                                    )}
                                                    {s.detail && <small data-detail>{s.detail}</small>}
                                                </div>
                                                <div data-state>
                                                    <span data-pill={s.status}>
                                                        <i />
                                                        {label(s.status)}
                                                    </span>
                                                    {s.version && <small data-version title={s.version}>{s.version}</small>}
                                                    <small data-where>
                                                        {s.location}
                                                        {s.ms !== undefined && s.ms !== null && s.status == "running" ? ` · ${Math.round(s.ms)} ms` : ""}
                                                    </small>
                                                    {s.manage && (
                                                        <a href={s.manage} data-manage onclick={(e: Event) => (e.preventDefault(), m.route.set(s.manage!))}>
                                                            {$L.l4246}
                                                        </a>
                                                    )}
                                                </div>
                                            </li>
                                        ))}
                                    </ul>
                                </article>
                            ))}
                        </div>
                    )}
                </section>
            );
        },
    };
};
