import type { Collab } from "./collab";

type Member = Collab.OrgMember;

const AGENT_SUFFIX = /\s*\(AI agent\)\s*$/i;

/** Display name: an AI agent's "(AI agent)" suffix is shown as a badge instead. */
export const orgName = (x: Member) => {
    if (x.kind != "agent") return x.name;
    const n = x.name.replace(AGENT_SUFFIX, "");
    const i = n.indexOf("·");
    return (i < 0 ? n : n.slice(0, i)).trim();
};
/** Title: agents the part after "·" in their name; people their department, else their role. */
export const orgTitle = (x: Member) => {
    if (x.kind == "agent") {
        const i = x.name.indexOf("·");
        return i < 0 ? "" : x.name.slice(i + 1).replace(AGENT_SUFFIX, "").trim();
    }
    return x.department || x.roleName || "";
};
/** The access role (legacy grouping, kept for the old tree helpers). The chart groups by department, see orgDepartment. */
export const orgTeam = (x: Member) => x.roleName || "Other";

export const NO_DEPARTMENT = "No department";
/** The department an administrator recorded, else for an AI agent the area of its agent role ("Agent · Quality" → "Quality"); "" when unknown. */
export const orgArea = (x: Member) => {
    const d = x.department?.trim();
    if (d) return d;
    if (x.kind != "agent") return "";
    const i = (x.roleName ?? "").indexOf("·");
    return i < 0 ? "" : x.roleName!.slice(i + 1).trim();
};
/** The team shown on a card and used by the team filter: the department, never the access role. */
export const orgDepartment = (x: Member) => orgArea(x) || NO_DEPARTMENT;

/**
 * The lead agent of an accountable person: the one AI agent among their agents whose title is "Factory Manager" (also
 * Company, General or Chief Manager; for example "Atlas · Factory Manager"; "Product Manager" is not a lead). Agents accountable to the same person hang under it, so the chart reads
 * owner → lead agent → departments → agents. Read-only: nothing is stored and ownership is not touched; with none or
 * several such agents every agent stays directly under the accountable person.
 */
const leadCache = new WeakMap<Map<number, Member>, Map<number, number | null>>();
export const orgLeadAgent = (person: number, map: Map<number, Member>) => {
    let byPerson = leadCache.get(map);
    if (!byPerson) {
        byPerson = new Map();
        const leads = new Map<number, Array<number>>();
        map.forEach((a) => a.kind == "agent" && a.reportsTo != null && /^(factory|company|general|chief) manager$/i.test(orgTitle(a)) && leads.set(a.reportsTo, [...(leads.get(a.reportsTo) ?? []), a.id]));
        leads.forEach((ids, p) => byPerson!.set(p, ids.length == 1 ? ids[0]! : null));
        leadCache.set(map, byPerson);
    }
    return byPerson.get(person) ?? null;
};

const parentLink = (x: Member, map: Map<number, Member>) => {
    const r = x.reportsTo;
    if (r == null || x.kind != "agent") return r;
    const lead = orgLeadAgent(r, map);
    return lead != null && lead != x.id ? lead : r;
};

/** The person a member hangs under, or null (unknown, or would create a cycle). */
export const orgParentOf = (x: Member, map: Map<number, Member>) => {
    const r = parentLink(x, map);
    if (r == null || r == x.id || !map.has(r)) return null;
    const seen = new Set<number>();
    for (let cur: number | null | undefined = r; cur != null && !seen.has(cur); cur = map.has(cur) ? parentLink(map.get(cur)!, map) : null) {
        if (cur == x.id) return null;
        seen.add(cur);
    }
    return r;
};
/** The member at the top of x's reports-to chain; its team decides which team node x hangs under. */
export const orgRootOf = (x: Member, map: Map<number, Member>) => {
    let cur = x;
    for (let i = 0; i < 100; i++) {
        const p = orgParentOf(cur, map);
        if (p == null) break;
        cur = map.get(p)!;
    }
    return cur;
};
/** A member is drawn only when the team of the top of its reports-to chain is expanded (`expanded` holds `team:<name>` ids). */
export const orgVisibleMembers = (list: Array<Member>, expanded: Set<string>) => {
    const map = new Map(list.map((x) => [x.id, x]));
    return list.filter((x) => expanded.has(`team:${orgTeam(orgRootOf(x, map))}`));
};

// ---------------------------------------------------------------- condensed tree

export const ORG_ROOT = "org:root";
/** A department node: `team:<name>` under the company, `team:<parent key>><name>` under a person. */
export const teamKey = (t: string, parent: string = ORG_ROOT) => (parent == ORG_ROOT ? `team:${t}` : `team:${parent}>${t}`);
export const memberKey = (id: number) => `u:${id}`;

export type OrgRow = {
    key: string;
    parent: string | null;
    kind: "company" | "team" | "member";
    label: string;
    member?: Member;
    /** reports shown by the toggle (one level) and in total (all levels) */
    direct: number;
    total: number;
    open: boolean;
    depth: number;
};
export type OrgView = {
    /** 0 = the company, otherwise the member the chart is re-rooted on (focus mode) */
    root: number;
    /** keys (`team:…`, `u:<id>`) whose reports are shown */
    expanded: Set<string>;
    excludeAgents?: boolean;
    /** team filter: that department's members, the people they report to and everyone who reports to them */
    team?: string;
    /** only the root and its direct reports */
    directOnly?: boolean;
};

/** Reports-to structure of a list: children per member, members without a manager, totals per department. */
export const orgIndex = (list: Array<Member>) => {
    const map = new Map(list.map((x) => [x.id, x]));
    const kids = new Map<number, Array<Member>>();
    const roots: Array<Member> = [];
    const teamTotal = new Map<string, number>();
    [...list]
        .sort((a, b) => orgName(a).localeCompare(orgName(b)) || a.id - b.id)
        .forEach((x) => {
            const p = orgParentOf(x, map);
            if (p == null) roots.push(x);
            else kids.set(p, [...(kids.get(p) ?? []), x]);
        });
    list.forEach((x) => teamTotal.set(orgDepartment(x), (teamTotal.get(orgDepartment(x)) ?? 0) + 1));
    const memo = new Map<number, number>();
    const total = (id: number): number => {
        const hit = memo.get(id);
        if (hit != null) return hit;
        const n = (kids.get(id) ?? []).reduce((sum, k) => sum + 1 + total(k.id), 0);
        memo.set(id, n);
        return n;
    };
    return { map, kids, roots, teamTotal, total, teams: [...teamTotal.keys()].sort() };
};

/** The reporting chain from the top down to `id` (inclusive). */
export const orgChain = (list: Array<Member>, id: number) => {
    const map = new Map(list.map((x) => [x.id, x]));
    const chain: Array<Member> = [];
    for (let cur = map.get(id), i = 0; cur && i < 100; i++) {
        chain.unshift(cur);
        const p = orgParentOf(cur, map);
        cur = p == null ? undefined : map.get(p);
    }
    return chain;
};

/** Members of a department, the people above them in the reporting chain and everyone below them. */
export const orgTeamScope = (list: Array<Member>, team: string) => {
    const map = new Map(list.map((x) => [x.id, x]));
    const keep = new Set<number>();
    const mine = list.filter((x) => orgDepartment(x) == team);
    mine.forEach((x) => orgChain(list, x.id).forEach((c) => keep.add(c.id)));
    const down = (id: number) =>
        list.forEach((x) => {
            if (!keep.has(x.id) && orgParentOf(x, map) == id) {
                keep.add(x.id);
                down(x.id);
            }
        });
    mine.forEach((x) => down(x.id));
    return list.filter((x) => keep.has(x.id));
};

/**
 * How the reports of one manager are laid out: when they come from two or more other departments each department gets its
 * own node (Atlas → Engineering, Quality, …); everyone else hangs straight under the manager.
 */
export const orgGroups = (kids: Array<Member>, own: string, top = false) => {
    // the company's direct reports always sit in department nodes (never loose cards, even with a single department)
    if (top) return [...new Set(kids.map(orgDepartment))].sort().map((a) => ({ team: a, members: kids.filter((x) => orgDepartment(x) == a) }));
    const areas = new Set(kids.map(orgArea).filter((a) => a && a != own));
    if (areas.size < 2) return kids.map((x) => ({ team: "", members: [x] }));
    const direct = kids.filter((x) => !orgArea(x) || orgArea(x) == own).map((x) => ({ team: "", members: [x] }));
    return [...direct, ...[...areas].sort().map((a) => ({ team: a, members: kids.filter((x) => orgArea(x) == a) }))];
};

/** The rows (nodes) of the chart for a view: condensed unless expanded. */
export const orgRows = (list: Array<Member>, view: OrgView): Array<OrgRow> => {
    const base = view.excludeAgents ? list.filter((x) => x.kind != "agent") : list;
    const l = view.team ? orgTeamScope(base, view.team) : base;
    const idx = orgIndex(l);
    const rows: Array<OrgRow> = [];
    const isOpen = (key: string) => !view.directOnly && view.expanded.has(key);
    /** the reports of `owner` (null = the company) under `parent`, in department nodes when there are several */
    const emit = (parent: string, owner: Member | null, kids: Array<Member>, depth: number) =>
        orgGroups(kids, owner ? orgArea(owner) : "", !owner).forEach((g) => {
            if (!g.team) return g.members.forEach((x) => walk(x, parent, depth, false));
            const key = teamKey(g.team, parent),
                open = isOpen(key);
            rows.push({
                key,
                parent,
                kind: "team",
                label: g.team,
                direct: g.members.length,
                total: g.members.reduce((n, x) => n + 1 + idx.total(x.id), 0),
                open,
                depth,
            });
            open && g.members.forEach((x) => walk(x, key, depth + 1, false));
        });
    const walk = (x: Member, parent: string | null, depth: number, forceOpen: boolean) => {
        const key = memberKey(x.id),
            kids = idx.kids.get(x.id) ?? [],
            open = kids.length > 0 && (forceOpen || isOpen(key));
        rows.push({
            key,
            parent,
            kind: "member",
            label: orgName(x),
            member: x,
            direct: kids.length,
            total: idx.total(x.id),
            open,
            depth,
        });
        open && emit(key, x, kids, depth + 1);
    };
    const focus = view.root ? idx.map.get(view.root) : undefined;
    if (focus) {
        walk(focus, null, 0, view.directOnly || view.expanded.has(memberKey(focus.id)));
        return rows;
    }
    rows.push({ key: ORG_ROOT, parent: null, kind: "company", label: "Company", direct: idx.roots.length, total: l.length, open: true, depth: 0 });
    emit(ORG_ROOT, null, idx.roots, 1);
    return rows;
};

/** Keys of every node that has reports, so "Expand all" can open them. */
export const orgAllKeys = (list: Array<Member>) => {
    const open = new Set<string>();
    for (let i = 0; i < 100; i++) {
        const more = orgRows(list, { root: 0, expanded: open }).filter((r) => r.kind != "company" && r.total > 0 && !open.has(r.key));
        if (!more.length) break;
        more.forEach((r) => open.add(r.key));
    }
    return [...open];
};

/** Keys to open so the member `id` is drawn (every manager above and the department nodes on the way). */
export const orgRevealKeys = (list: Array<Member>, id: number) => {
    const chain = orgChain(list, id);
    const idx = orgIndex(list);
    const keys: Array<string> = [];
    let parent = ORG_ROOT,
        owner: Member | null = null,
        kids = idx.roots;
    chain.forEach((c, i) => {
        const g = orgGroups(kids, owner ? orgArea(owner) : "", !owner).find((x) => x.members.some((m) => m.id == c.id));
        if (g?.team) keys.push(teamKey(g.team, parent));
        if (i < chain.length - 1) keys.push(memberKey(c.id));
        parent = memberKey(c.id);
        owner = c;
        kids = idx.kids.get(c.id) ?? [];
    });
    return keys;
};

// ---------------------------------------------------------------- stacked leaves

/** Leaf reports (no reports of their own) that share a parent are stacked in one column when there are two or more. */
export const orgStacks = (rows: Array<OrgRow>) => {
    const byParent = new Map<string, Array<OrgRow>>();
    rows.forEach((r) => r.kind == "member" && r.parent && r.total == 0 && byParent.set(r.parent, [...(byParent.get(r.parent) ?? []), r]));
    const stacks = new Map<string, Array<OrgRow>>();
    byParent.forEach((leaves, parent) => leaves.length >= 2 && stacks.set(parent, leaves));
    return stacks;
};

// ---------------------------------------------------------------- tidy layout (used by the export)

export type OrgBox = { x: number; y: number };
/** A simple top-down tree layout: parents sit over their children; leaf reports of one parent stack in a column. */
export const orgLayout = (rows: Array<OrgRow>, w: number, h: number, gx: number, gy: number) => {
    const kids = new Map<string | null, Array<OrgRow>>();
    rows.forEach((r) => kids.set(r.parent, [...(kids.get(r.parent) ?? []), r]));
    const stacks = orgStacks(rows);
    const stacked = new Set([...stacks.values()].flat().map((r) => r.key));
    const pos = new Map<string, OrgBox>();
    let slot = 0;
    const place = (r: OrgRow, depth: number): number => {
        const ch = (kids.get(r.key) ?? []).filter((c) => !stacked.has(c.key));
        const leaves = stacks.get(r.key) ?? [];
        const xs = ch.map((c) => place(c, depth + 1));
        if (leaves.length) {
            const x = slot++ * (w + gx);
            leaves.forEach((c, i) => pos.set(c.key, { x, y: (depth + 1 + i) * (h + gy) }));
            xs.push(x);
        }
        xs.sort((a, b) => a - b);
        const x = xs.length ? (xs[0]! + xs[xs.length - 1]!) / 2 : slot++ * (w + gx);
        pos.set(r.key, { x, y: depth * (h + gy) });
        return x;
    };
    (kids.get(null) ?? []).forEach((r) => place(r, 0));
    let width = 0,
        height = 0;
    pos.forEach((p) => ((width = Math.max(width, p.x + w)), (height = Math.max(height, p.y + h))));
    return { pos, width, height };
};
