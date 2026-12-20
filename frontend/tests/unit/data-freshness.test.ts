import { describe, expect, it, vi } from "vitest";

vi.mock("@core/utilities", () => ({ $U: { http: { query: vi.fn(() => new Promise(() => {})) }, dialog: {} } }));

import { DataStaleBadge, freshnessOf, productIdsOf } from "@elements/DataFreshness";

describe("data freshness badge", () => {
    it("takes the product ids from a board's sources and ignores everything else", () => {
        expect(productIdsOf([{ from: "product", entity: { id: 7 } }, { from: "repository", entity: { id: "abc" } }, { from: "product", entity: { id: "9" } }])).toEqual([7, 9]);
        expect(productIdsOf(undefined)).toEqual([]);
    });

    it("asks nothing and shows nothing when there is nothing to check", () => {
        expect(freshnessOf([], [])).toBeUndefined();
        expect(DataStaleBadge.view({ attrs: { products: [] } } as any)).toBeNull();
    });

    it("shows nothing until the answer says stale (a pending or failed lookup is no warning)", () => {
        expect(DataStaleBadge.view({ attrs: { products: [123456] } } as any)).toBeNull();
    });
});
