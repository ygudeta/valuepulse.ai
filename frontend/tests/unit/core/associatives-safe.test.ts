import { describe, test, expect } from "vitest";
import { $A } from "@core/associatives";

describe("$A.safe", () => {
    test("label resolves repository tokens case-insensitively", () => {
        expect($A.safe.label("repository", "TABLE")).toBe($A.labels.repository.table);
        expect($A.safe.label("repository", "unknown-type", "fallback")).toBe("unknown-type");
        expect($A.safe.label("repository", undefined)).toBe($A.labels.fallback);
    });

    test("icon resolves repository icons", () => {
        expect($A.safe.icon("repository", "table")).toBe($A.icons.repository.table);
        expect($A.safe.icon("repository", undefined)).toBe($A.icons.fallback);
    });

    test("color resolves palette entries", () => {
        expect($A.safe.color("rgb", undefined)).toBe($A.colors.fallback);
    });
});

describe("$A.computed.repository", () => {
    test("returns tabular meta for tables and views", () => {
        expect($A.computed.repository("table")).toEqual({
            icons: $A.icons.columns,
            items: expect.any(String),
        });
        expect($A.computed.repository("view")).toEqual({
            icons: $A.icons.columns,
            items: expect.any(String),
        });
    });

    test("returns API meta for api artifacts", () => {
        expect($A.computed.repository("api").icons).toBe($A.icons.api);
    });

    test("returns container meta for schema-like types", () => {
        expect($A.computed.repository("schema").icons).toBe($A.icons.repository);
        expect($A.computed.repository("database").items).toBeTruthy();
    });

    test("falls back for unknown artifact types", () => {
        expect($A.computed.repository("unknown" as VPTypeData.Artifact).icons).toBe($A.icons.repository);
    });
});

describe("$A structure", () => {
    test("exposes platform and status label groups", () => {
        expect($A.labels.status.active).toBeTruthy();
        expect($A.labels.figure.rows).toBeTruthy();
        expect($A.labels.widgets.chart).toBeTruthy();
    });

    test("exposes UI icon sets", () => {
        expect($A.icons.ui.copy).toBeTruthy();
        expect($A.icons.repository.table).toBeTruthy();
    });
});
