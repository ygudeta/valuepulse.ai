import m from "mithril";
import { $U } from "@core/utilities";
import { NoData } from "@elements/NoData";
import { SkeletonTable } from "@elements/SkeletonTable";
import { AuditTrail } from "@elements/AuditTrail";

interface EntityAudit {
    dialog: VPTypeApp.DialogAttributes;
    entity: VPTypeEntities.Source["entity"];
    state: VPTypeApp.ArchetypeState<any, true>;
    extras: { from: string };
}

type Entry = { id: number; at: string; summary: string; allowed: boolean; channel?: string };

/** What an account (a person or an agent) did, newest first, from the company audit log. */
const AccountHistory: m.ClosureComponent<{ id: string }> = ({ attrs }) => {
    let events: Entry[] | null = null;
    let total = 0;
    let failed = "";
    const load = async () => {
        try {
            const r = await $U.http.query<{ total: number; events: Entry[] }>({
                method: "GET",
                url: `/audit/log?UserId=${encodeURIComponent(attrs.id)}&Skip=${events?.length ?? 0}&Limit=50`,
                background: true,
            });
            events = [...(events ?? []), ...r.events];
            total = r.total;
        } catch (e: any) {
            failed = e?.response?.message ?? "The history could not be loaded.";
        }
        m.redraw();
    };
    load();
    return {
        view: () => {
            if (failed) return <p role="alert">{failed}</p>;
            if (!events) return m(SkeletonTable);
            return (
                <div data-account-history class="vp:p-2">
                    {events.length == 0 && <p>No activity yet.</p>}
                    <ul>
                        {events.map((e) => (
                            <li class="vp:py-1 vp:border-b vp:border-base-300">
                                <span>{e.summary}{e.allowed ? "" : " (refused)"}</span>
                                <span class="vp:block vp:text-xs vp:opacity-70">{new Date(e.at).toLocaleString()}{e.channel ? ` · ${e.channel}` : ""}</span>
                            </li>
                        ))}
                    </ul>
                    {events.length < total && (
                        <button type="button" class="vp:btn vp:btn-xs vp:mt-2" onclick={load}>Show more</button>
                    )}
                </div>
            );
        },
    };
};

/** Data products and connections get the full audit trail; other kinds keep the generic view for now. */
export const EntityAudit: m.ClosureComponent<EntityAudit> = ({ attrs }) => {
    const {
        state,
        entity,
        extras: { from },
    } = attrs;
    const full = (from == "product" || from == "connection") && (entity as any)?.id != null;
    const person = from == "user" && (entity as any)?.id != null;
    full || person || state.touched || state.get();
    return {
        view: () => {
            if (person) return m(AccountHistory, { id: String((entity as any).id) });
            if (full) return m(AuditTrail, { kind: from as "product" | "connection", id: (entity as any).id });
            const audit = state.data;
            return !state.touched ? m(SkeletonTable) : !audit ? m(NoData, { state }) : <div>Audit ({from})</div>;
        },
    };
};
