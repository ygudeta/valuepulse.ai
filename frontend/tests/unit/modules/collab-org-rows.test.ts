import { describe, expect, it } from "vitest";
import {
    memberKey,
    orgAllKeys,
    orgChain,
    orgDepartment,
    orgLayout,
    orgRevealKeys,
    orgRows,
    orgStacks,
    teamKey,
    ORG_ROOT,
} from "@modules/collab/orgTree";
import { pdfFromJpeg } from "@modules/collab/orgExport";
import type { Collab } from "@modules/collab/collab";

const P = (id: number, name: string, reportsTo: number | null = null, extra: Partial<Collab.OrgMember> = {}): Collab.OrgMember => ({
    id,
    name,
    kind: "person",
    roleName: "Member",
    reportsTo,
    directReports: 0,
    ...extra,
});
const A = (id: number, name: string, reportsTo: number | null, extra: Partial<Collab.OrgMember> = {}): Collab.OrgMember => ({
    ...P(id, `${name} · Role (AI agent)`, reportsTo),
    kind: "agent",
    roleName: "Agent · Engineering",
    ...extra,
});
const list: Array<Collab.OrgMember> = [
    P(1, "Ada", null, { directReports: 2, department: "Management" }),
    P(2, "Ben", 1, { directReports: 1, department: "Management" }),
    P(3, "Cy", 2, { department: "Management" }),
    A(4, "Synapse", 1),
    P(5, "Dee", null, { roleName: "Analyst", department: "Finance" }),
];

describe("org rows: condensed by default", () => {
    it("shows only the company and its direct reports (departments)", () => {
        const rows = orgRows(list, { root: 0, expanded: new Set() });
        expect(rows.map((r) => r.key)).toEqual([ORG_ROOT, teamKey("Finance"), teamKey("Management")]);
        expect(rows.every((r) => r.parent == null || r.parent == ORG_ROOT)).toBe(true);
    });
    it("a toggle shows direct and total reports and opens one level", () => {
        const closed = orgRows(list, { root: 0, expanded: new Set([teamKey("Management")]) });
        const ada = closed.find((r) => r.key == memberKey(1))!;
        expect(ada.direct).toBe(2);
        expect(ada.total).toBe(3); // Ben, Cy and the agent
        expect(ada.open).toBe(false);
        expect(closed.some((r) => r.key == memberKey(2))).toBe(false);
        const open = orgRows(list, { root: 0, expanded: new Set([teamKey("Management"), memberKey(1)]) });
        expect(open.filter((r) => r.parent == memberKey(1)).map((r) => r.key)).toEqual([memberKey(2), memberKey(4)]);
    });
    it("Expand all opens every level, collapse returns to the condensed view", () => {
        const all = orgRows(list, { root: 0, expanded: new Set(orgAllKeys(list)) });
        expect(all).toHaveLength(list.length + 1 + 2); // members + company + two departments
        expect(orgRows(list, { root: 0, expanded: new Set() })).toHaveLength(3);
    });
    it("directOnly keeps the root and its direct reports", () => {
        const rows = orgRows(list, { root: 0, expanded: new Set(orgAllKeys(list)), directOnly: true });
        expect(rows.map((r) => r.key)).toEqual([ORG_ROOT, teamKey("Finance"), teamKey("Management")]);
        const focus = orgRows(list, { root: 1, expanded: new Set(), directOnly: true });
        expect(focus.map((r) => r.key)).toEqual([memberKey(1), memberKey(2), memberKey(4)]);
    });
    it("excludeAgents removes AI agents everywhere", () => {
        const rows = orgRows(list, { root: 0, expanded: new Set(orgAllKeys(list)), excludeAgents: true });
        expect(rows.some((r) => r.member?.kind == "agent")).toBe(false);
        expect(rows.find((r) => r.key == memberKey(1))!.direct).toBe(1);
    });
});

describe("team filter limits the chart (A30)", () => {
    const all = new Set(orgAllKeys(list));
    it("a department with no reporting lines shows only that department", () => {
        const rows = orgRows(list, { root: 0, expanded: all, team: "Finance" });
        expect(rows.map((r) => r.key)).toEqual([ORG_ROOT, teamKey("Finance"), memberKey(5)]);
    });
    it("keeps the people the department reports to, drops unrelated people", () => {
        const rows = orgRows(list, { root: 0, expanded: all, team: "Engineering" });
        const keys = rows.map((r) => r.key);
        expect(keys).toContain(memberKey(4));
        expect(keys).toContain(memberKey(1));
        expect(keys).not.toContain(memberKey(3));
        expect(keys).not.toContain(memberKey(5));
    });
    it("clearing the team restores the full view", () => {
        expect(orgRows(list, { root: 0, expanded: all, team: "" })).toHaveLength(list.length + 3);
    });
});

describe("departments and the AI-agent hierarchy", () => {
    // every agent reports to the person accountable for it (the owner); the owner's access role is "Superadmin"
    const org: Array<Collab.OrgMember> = [
        P(1, "Owner", null, { roleName: "Superadmin", department: "Management", directReports: 6 }),
        A(2, "Atlas", 1, { department: "Management" }),
        A(3, "Meridian", 1, { department: "Engineering" }),
        A(4, "Verity", 1, { department: "Quality", roleName: "Agent · Quality" }),
        A(5, "Synapse", 1, { department: "Engineering" }),
        A(6, "Forge", 1, { department: "Engineering" }),
        A(7, "Pixel", 1, { department: "Engineering" }),
        P(8, "Newbie", null, { roleName: "New member" }),
    ];
    it("never uses the access role as a team", () => {
        expect(orgDepartment(org[0]!)).toBe("Management");
        expect(orgDepartment(org[7]!)).toBe("No department");
        const rows = orgRows(org, { root: 0, expanded: new Set(orgAllKeys(org)) });
        const labels = rows.filter((r) => r.kind == "team").map((r) => r.label);
        expect(labels).not.toContain("Superadmin");
        expect(labels).not.toContain("New member");
    });
    it("an agent without a recorded department falls back to the area of its agent role", () => {
        expect(orgDepartment(A(9, "Loose", null, { department: null, roleName: "Agent · Operations" }))).toBe("Operations");
    });
    it("opens condensed: the company and department nodes only, no manager expanded", () => {
        const rows = orgRows(org, { root: 0, expanded: new Set() });
        expect(rows.map((r) => r.key)).toEqual([ORG_ROOT, teamKey("Management"), teamKey("No department")]);
    });
    it("the company's direct reports sit in a department node even when there is only one department", () => {
        const one = [P(1, "A", null, { department: "Sales" }), P(2, "B", null, { department: "Sales" })];
        expect(orgRows(one, { root: 0, expanded: new Set() }).map((r) => r.key)).toEqual([ORG_ROOT, teamKey("Sales")]);
    });
    it("an owner's agents are grouped in one node per department", () => {
        const rows = orgRows(org, { root: 0, expanded: new Set([teamKey("Management"), memberKey(1)]) });
        expect(rows.map((r) => r.key)).toEqual([
            ORG_ROOT,
            teamKey("Management"),
            memberKey(1),
            memberKey(2),
            teamKey("Engineering", memberKey(1)),
            teamKey("Quality", memberKey(1)),
            teamKey("No department"),
        ]);
        expect(rows.find((r) => r.key == teamKey("Engineering", memberKey(1)))!.total).toBe(4);
    });
    it("stacks leaf reports of a department node in one column", () => {
        const rows = orgRows(org, { root: 0, expanded: new Set(orgAllKeys(org)) });
        const stacks = orgStacks(rows);
        const eng = teamKey("Engineering", memberKey(1));
        expect([...stacks.keys()]).toEqual([eng]);
        expect(stacks.get(eng)!.map((r) => r.key)).toEqual([memberKey(6), memberKey(3), memberKey(7), memberKey(5)]);
        const { pos } = orgLayout(rows, 100, 40, 10, 20);
        const ids = [6, 3, 7, 5];
        expect(new Set(ids.map((i) => pos.get(memberKey(i))!.x)).size).toBe(1);
        const ys = ids.map((i) => pos.get(memberKey(i))!.y);
        expect(ys).toEqual([...ys].sort((a, b) => a - b));
        expect(new Set(ys).size).toBe(4);
    });
    it("reveal keys open the department, the manager and the department node on the way", () => {
        expect(orgRevealKeys(org, 5)).toEqual([teamKey("Management"), memberKey(1), teamKey("Engineering", memberKey(1))]);
    });
});

describe("focus mode", () => {
    it("re-roots on a person, showing their reports when opened", () => {
        const rows = orgRows(list, { root: 2, expanded: new Set([memberKey(2)]) });
        expect(rows.map((r) => [r.key, r.parent])).toEqual([
            [memberKey(2), null],
            [memberKey(3), memberKey(2)],
        ]);
    });
    it("builds the reporting chain top-down for the breadcrumb", () => {
        expect(orgChain(list, 3).map((x) => x.id)).toEqual([1, 2, 3]);
        expect(orgChain(list, 999)).toEqual([]);
    });
    it("reveal keys open the department and every manager above", () => {
        expect(orgRevealKeys(list, 3)).toEqual([teamKey("Management"), memberKey(1), memberKey(2)]);
    });
    it("ignores a cycle in reports-to and an unknown manager", () => {
        const odd = [P(1, "A", 2), P(2, "B", 1), P(3, "C", 99)];
        const rows = orgRows(odd, { root: 0, expanded: new Set(orgAllKeys(odd)) });
        expect(rows.filter((r) => r.kind == "member")).toHaveLength(3);
    });
});

describe("layout and export file", () => {
    it("places a parent centred over its children, top-down", () => {
        const rows = orgRows(list, { root: 0, expanded: new Set(orgAllKeys(list)) });
        const { pos, width, height } = orgLayout(rows, 100, 40, 10, 20);
        const root = pos.get(ORG_ROOT)!;
        expect(root.y).toBe(0);
        expect(pos.get(teamKey("Management"))!.y).toBe(60);
        const kids = rows.filter((r) => r.parent == ORG_ROOT).map((r) => pos.get(r.key)!.x);
        expect(root.x).toBe((kids[0]! + kids[kids.length - 1]!) / 2);
        expect(width).toBeGreaterThan(0);
        expect(height).toBeGreaterThan(60);
    });
    it("wraps a JPEG into a one-page PDF with a valid xref", () => {
        const pdf = new TextDecoder("latin1").decode(pdfFromJpeg(new Uint8Array([0xff, 0xd8, 0xff, 0xd9]), 320, 200));
        expect(pdf.startsWith("%PDF-1.4")).toBe(true);
        expect(pdf).toContain("/MediaBox [0 0 320 200]");
        expect(pdf).toContain("/DCTDecode");
        const at = Number(/startxref\n(\d+)/.exec(pdf)![1]);
        expect(pdf.slice(at, at + 4)).toBe("xref");
        expect(pdf.trimEnd().endsWith("%%EOF")).toBe(true);
    });
});
