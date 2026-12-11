import m from "mithril";
import { $L } from "@core/locales";

/** Areas that reach raw data; any permission in one makes a role technical (mirrors the backend's RoleTemplates). */
export const TECHNICAL_AREAS: Record<string, string> = {
    repositories: "Tables",
    connections: "Connections",
    explorer: "Raw queries",
    jobs: "Jobs",
};

/** Technical access from a role's permissions, as `{ scopeKey: [permissionKey] }`. */
export const accessOf = (scopes: Record<string, Iterable<string> | undefined>) => {
    const areas = Object.keys(TECHNICAL_AREAS).filter((k) => [...(scopes[k] ?? [])].length > 0).map((k) => TECHNICAL_AREAS[k]);
    return { technical: areas.length > 0, areas };
};

/** "Technical" or "Business" chip; with `explain`, the sentence that says what it means for members. */
export const RoleAccessBadge: m.Component<{ access?: { technical: boolean; areas: string[] }; explain?: boolean }> = {
    view: ({ attrs: { access, explain } }) => {
        if (!access) return null;
        const chip = (
            <span data-role-access={access.technical ? "technical" : "business"} title={access.technical ? access.areas.join(", ") : undefined}>
                <i class={access.technical ? "vp:i-[tabler--database]" : "vp:i-[tabler--layout-dashboard]"} />
                {access.technical ? $L.l1775 : $L.l1776}
            </span>
        );
        if (!explain) return chip;
        return (
            <div data-role-access-explain>
                {chip}
                <small>{access.technical ? $L.l1771.replace("%a%", access.areas.join(", ")) : $L.l1772}</small>
            </div>
        );
    },
};
