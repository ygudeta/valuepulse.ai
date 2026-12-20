import m from "mithril";
import { $U } from "@core/utilities";

/**
 * How many sharing requests from outside AI clients wait for this person. The menu shows it next to "Approvals" so the
 * owner learns something is waiting well before the 7 days run out. Refreshed when a page loads and after a decision.
 */
export const mcpPending = {
    count: 0,
    loaded: false,
    loading: false,
    refresh(force = false) {
        if (mcpPending.loading || (mcpPending.loaded && !force)) return;
        mcpPending.loading = true;
        $U.http
            .query<any>({ url: "/mcp-approvals?limit=200", background: true } as any)
            .then((r: any) => {
                const items: Array<{ status: string }> = r?.data ?? r ?? [];
                mcpPending.count = Array.isArray(items) ? items.filter((i) => i.status == "pending").length : 0;
            })
            .catch(() => undefined)
            .finally(() => ((mcpPending.loading = false), (mcpPending.loaded = true), m.redraw()));
    },
};
