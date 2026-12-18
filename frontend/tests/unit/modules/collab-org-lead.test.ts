import { describe, expect, it } from "vitest";
import { memberKey, orgAllKeys, orgChain, orgLeadAgent, orgParentOf, orgRows, teamKey } from "@modules/collab/orgTree";
import type { Collab } from "@modules/collab/collab";

const M = (id: number, name: string, kind: "person" | "agent", reportsTo: number | null, department: string | null): Collab.OrgMember => ({
    id,
    name,
    kind,
    roleName: kind == "agent" ? "Agent · Engineering" : "Superadmin",
    department,
    reportsTo,
    directReports: 0,
});
const org = [
    M(1, "Owner", "person", null, "Management"),
    M(2, "Atlas · Factory Manager (AI agent)", "agent", 1, "Management"),
    M(3, "Synapse · Staff Engineer (AI agent)", "agent", 1, "Engineering"),
    M(4, "Forge · Backend Engineer (AI agent)", "agent", 1, "Engineering"),
    M(5, "Verity · Release Certifier (AI agent)", "agent", 1, "Quality"),
];

describe("lead agent: owner → Atlas → departments → agents", () => {
    const map = new Map(org.map((x) => [x.id, x]));
    it("the one agent titled Manager leads the agents accountable to the same person", () => {
        expect(orgLeadAgent(1, map)).toBe(2);
        expect(orgParentOf(org[2]!, map)).toBe(2);
        expect(orgParentOf(org[1]!, map)).toBe(1);
        expect(orgChain(org, 3).map((x) => x.id)).toEqual([1, 2, 3]);
    });
    it("the accountable person stays on the member (reportsTo is unchanged)", () => {
        expect(org[2]!.reportsTo).toBe(1);
    });
    it("lays agents out under the lead agent in department nodes; counts follow the drawn tree", () => {
        const rows = orgRows(org, { root: 0, expanded: new Set(orgAllKeys(org)) });
        const atlas = rows.find((r) => r.key == memberKey(2))!;
        expect(atlas.parent).toBe(memberKey(1));
        expect(atlas.direct).toBe(3);
        const eng = rows.find((r) => r.key == teamKey("Engineering", memberKey(2)))!;
        expect(eng.total).toBe(2);
        expect(rows.find((r) => r.key == memberKey(3))!.parent).toBe(eng.key);
    });
    it("with no or several Manager agents every agent stays under the accountable person", () => {
        const none = org.filter((x) => x.id != 2);
        expect(orgParentOf(none[1]!, new Map(none.map((x) => [x.id, x])))).toBe(1);
        const two = [...org, M(6, "Beta · Factory Manager (AI agent)", "agent", 1, "Operations")];
        expect(orgParentOf(two[2]!, new Map(two.map((x) => [x.id, x])))).toBe(1);
        // a Product Manager is a specialist, not the lead
        const pm = [...org.filter((x) => x.id != 2), M(7, "Quill · Product Manager (AI agent)", "agent", 1, "Product")];
        expect(orgLeadAgent(1, new Map(pm.map((x) => [x.id, x])))).toBeNull();
    });
});
