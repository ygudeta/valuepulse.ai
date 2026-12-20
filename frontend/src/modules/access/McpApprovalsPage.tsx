import m from "mithril";
import { $U } from "@core/utilities";
import { PageWrapper } from "@elements/PageWrapper";
import { mcpPending } from "@modules/access/mcpPending";

type Item = {
    id: string;
    kind: "dashboard_share" | "document_share";
    resourceId: string;
    resourceName: string;
    change: Record<string, string>;
    status: "pending" | "approved" | "rejected" | "expired";
    requestedAt: string;
    expiresAt: string;
    url: string;
};

const when = (iso?: string | null) => (iso ? new Date(iso).toLocaleString() : "");

const what = (i: Item) =>
    i.kind == "dashboard_share"
        ? `Share the dashboard with everyone in the company (${i.change.level == "ai" ? "view and ask PulseIQ" : "view"})`
        : `Share the file with ${i.change.team ? `the team "${i.change.team}"` : `person ${i.change.person}`} as ${i.change.role}`;

/**
 * Approvals: sharing that an outside AI client (through MCP) asked for. The dashboard or file was created private; it is
 * shared only when its owner approves here, exactly as recorded. Rejecting, or doing nothing for 7 days, shares nothing.
 */
export const McpApprovalsPage: m.ClosureComponent = () => {
    let items: Array<Item> = [],
        loading = true,
        busy = "",
        error = "";
    const load = () =>
        $U.http
            .query<any>({ url: "/mcp-approvals?limit=200", background: true } as any)
            .then((r: any) => ((items = r?.data ?? r ?? []), mcpPending.refresh(true)))
            .catch((e: any) => (error = e?.response?.message || "Could not load the requests."))
            .finally(() => ((loading = false), m.redraw()));
    load();
    const decide = (i: Item, what: "approve" | "reject") => {
        busy = i.id + what;
        error = "";
        $U.http
            .query({ url: `/mcp-approvals/${i.id}/${what}`, method: "POST", body: {} } as any)
            .then(() =>
                $U.toast.open({
                    type: "success",
                    message: `${i.resourceName}: ${what == "approve" ? "shared as requested" : "not shared"}`,
                }),
            )
            .catch((e: any) => (error = e?.response?.message || "That didn't work. Try again."))
            .finally(() => ((busy = ""), load()));
    };
    return {
        view: () =>
            m(
                PageWrapper,
                { className: "McpApprovalsPage" },
                <article class="vp:mx-auto vp:grid vp:max-w-3xl vp:gap-4 vp:p-4" data-mcp-approvals>
                    <header>
                        <h1 class="vp:text-xl vp:font-semibold">Approvals</h1>
                        <p class="vp:text-sm vp:opacity-70">
                            Sharing that an outside AI client asked for. Nothing is shared until you approve it here.
                        </p>
                    </header>
                    {error && (
                        <div class="vp:alert vp:alert-error" role="alert">
                            {error}
                        </div>
                    )}
                    {loading && <span class="vp:loading vp:loading-spinner" />}
                    {!loading && !items.length && <p class="vp:opacity-70">Nothing is waiting for your approval.</p>}
                    {items.map((i) => (
                        <section class="vp:card vp:border vp:border-base-300 vp:p-4" data-approval data-status={i.status}>
                            <div class="vp:flex vp:items-start vp:justify-between vp:gap-3">
                                <div class="vp:grid vp:gap-1">
                                    <b data-approval-name>{i.resourceName}</b>
                                    <span class="vp:text-sm" data-approval-what>
                                        {what(i)}
                                    </span>
                                    <span class="vp:text-xs vp:opacity-60">
                                        Asked {when(i.requestedAt)} · expires {when(i.expiresAt)}
                                    </span>
                                    <a
                                        class="vp:link vp:text-sm"
                                        href={i.url}
                                        aria-label={`Open it: ${i.resourceName}`}
                                        onclick={(e: Event) => (e.preventDefault(), m.route.set(i.url))}
                                    >
                                        Open it
                                    </a>
                                </div>
                                {i.status == "pending" ? (
                                    <div class="vp:flex vp:gap-2">
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-sm vp:btn-primary"
                                            data-approve
                                            aria-label={`Approve: ${i.resourceName}`}
                                            disabled={!!busy}
                                            onclick={() => decide(i, "approve")}
                                        >
                                            Approve
                                        </button>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-sm vp:btn-ghost"
                                            data-reject
                                            aria-label={`Reject: ${i.resourceName}`}
                                            disabled={!!busy}
                                            onclick={() => decide(i, "reject")}
                                        >
                                            Reject
                                        </button>
                                    </div>
                                ) : (
                                    <span class="vp:badge" data-approval-status>
                                        {i.status}
                                    </span>
                                )}
                            </div>
                        </section>
                    ))}
                </article>,
            ),
    };
};
