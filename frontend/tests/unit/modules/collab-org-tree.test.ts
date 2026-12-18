import { describe, expect, it } from "vitest";
import { orgParentOf, orgRootOf, orgVisibleMembers } from "@modules/collab/CollabOrg";

const mk = (id: number, roleName: string, reportsTo: number | null = null) => ({
    id,
    kind: "person" as const,
    name: `P${id}`,
    roleName,
    reportsTo,
});
const ids = (l: Array<{ id: number }>) => l.map((x) => x.id).sort();

describe("org chart collapse visibility", () => {
    it("draws only members of expanded teams", () => {
        const list = [mk(1, "A"), mk(2, "A"), mk(3, "B")];
        expect(ids(orgVisibleMembers(list, new Set(["team:A"])))).toEqual([1, 2]);
        expect(ids(orgVisibleMembers(list, new Set()))).toEqual([]);
    });
    it("follows the team of the top of the reports-to chain (cross-team)", () => {
        // 3 (team B) reports to 1 (team A): it collapses and expands with A, not B.
        const list = [mk(1, "A"), mk(3, "B", 1), mk(4, "B")];
        expect(ids(orgVisibleMembers(list, new Set(["team:A"])))).toEqual([1, 3]);
        expect(ids(orgVisibleMembers(list, new Set(["team:B"])))).toEqual([4]);
    });
    it("terminates on reports-to cycles and treats a self-report as no parent", () => {
        const list = [mk(1, "A", 2), mk(2, "B", 1), mk(3, "A", 3)];
        const map = new Map(list.map((x) => [x.id, x]));
        expect(orgParentOf(list[2], map)).toBeNull();
        expect(orgRootOf(list[0], map)).toBeTruthy();
        expect(ids(orgVisibleMembers(list, new Set(["team:A", "team:B"])))).toEqual([1, 2, 3]);
    });
});
