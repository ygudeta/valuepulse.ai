import { describe, test, expect } from "vitest";
import { $A } from "@core/associatives";

describe("$A associatives", () => {
    test("provides fallback label", () => {
        expect($A.labels.fallback).toBeTruthy();
    });

    test("maps repository artifact types", () => {
        expect($A.labels.repository.table).toBeTruthy();
        expect($A.labels.repository.database).toBeTruthy();
        expect($A.labels.repository.asset).toBeTruthy();
    });

    test("maps entity labels", () => {
        expect($A.labels.entities.product).toBeTruthy();
        expect($A.labels.entities.user).toBeTruthy();
        expect($A.labels.entities.workflow).toBeTruthy();
    });

    test("exposes chart color palette", () => {
        expect($A.colors.rgb.length).toBeGreaterThan(0);
        expect($A.colors.rgb[0]).toMatch(/^\d+,\s*\d+,\s*\d+$/);
    });

    test("indexes icons by repository type", () => {
        expect($A.icons.repository.table).toBeTruthy();
        expect($A.icons.repository.view).toBeTruthy();
    });
});
