import m from "mithril";
import { describe, test, expect, afterEach, beforeEach } from "vitest";
import { $U } from "@core/utilities";
import { mockLoggedInUser } from "../../helpers/mockAuth";
import { setupMockHttp } from "../../helpers/mockHttp";
import { cleanupComponent, renderComponentAsync } from "../../helpers/render";
import { AppLogo } from "@elements/AppLogo";
import { BOLinks } from "@elements/BOLinks";
import { CopyText } from "@elements/CopyText";
import { DialogPanel } from "@elements/DialogPanel";
import { ErrorPanel } from "@elements/ErrorPanel";
import { FormChecks } from "@elements/FormChecks";
import { FormRadios } from "@elements/FormRadios";
import { FormSelect } from "@elements/FormSelect";
import { FormTextarea } from "@elements/FormTextarea";
import { ListFilter } from "@elements/ListFilter";
import { ListSort } from "@elements/ListSort";
import { NoData } from "@elements/NoData";
import { PanelToggle } from "@elements/PanelToggle";
import { RequiredField } from "@elements/RequiredField";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { mockDialog } from "../../fixtures/dialog";

describe("Form elements", () => {
    let root: HTMLElement | undefined;

    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("FormSelect renders options and binds target field", async () => {
        const target = { status: "active" };
        root = await renderComponentAsync(FormSelect, {
            target,
            field: "status",
            title: "Status",
            options: [
                { id: "active", name: "Active" },
                { id: "draft", name: "Draft" },
            ],
        });
        expect(root.querySelector("select")).toBeTruthy();
        expect(root.textContent).toContain("Active");
    });

    test("FormTextarea renders with required marker", async () => {
        root = await renderComponentAsync(FormTextarea, {
            target: { note: "hello" },
            field: "note",
            title: "Note",
            required: true,
        });
        expect(root.querySelector("textarea")).toBeTruthy();
        expect(root.querySelector(".RequiredField, i")).toBeTruthy();
    });

    test("FormChecks renders checkbox group", async () => {
        root = await renderComponentAsync(FormChecks, {
            target: { flags: ["a"] },
            field: "flags",
            title: "Flags",
            options: [
                { id: "a", name: "Alpha" },
                { id: "b", name: "Beta" },
            ],
        });
        expect(root.querySelectorAll("input[type=checkbox]").length).toBe(2);
    });

    test("FormRadios renders radio group", async () => {
        root = await renderComponentAsync(FormRadios, {
            target: { mode: "simple" },
            field: "mode",
            title: "Mode",
            options: [
                { id: "simple", label: "Simple" },
                { id: "advanced", label: "Advanced" },
            ],
        });
        expect(root.querySelectorAll("input[type=radio]").length).toBe(2);
    });
});

describe("UI elements", () => {
    let root: HTMLElement | undefined;
    let collectionState: ReturnType<typeof $U.http.collection>;

    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
        collectionState = $U.http.collection({
            path: "/proto/data/products.collection.json",
            status: {},
        });
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("AppLogo renders SVG", async () => {
        root = await renderComponentAsync(AppLogo, { size: 2 });
        expect(root.querySelector("svg.AppLogo")).toBeTruthy();
    });

    test("BOLinks renders back-office navigation", async () => {
        root = await renderComponentAsync(BOLinks);
        expect(root.querySelector(".vp\\:join")).toBeTruthy();
        expect(root.querySelectorAll("a").length).toBeGreaterThanOrEqual(2);
    });

    test("CopyText renders copy button", async () => {
        root = await renderComponentAsync(CopyText, { value: "copy-me" });
        expect(root.querySelector("[data-copy-text]")).toBeTruthy();
    });

    test("DialogPanel renders modal shell", async () => {
        root = await renderComponentAsync({
            view: () => m(DialogPanel, mockDialog(), "Panel body"),
        });
        expect(root.querySelector(".DialogPanel")).toBeTruthy();
        expect(root.textContent).toContain("Panel body");
    });

    test("ErrorPanel renders HTTP error table", async () => {
        root = await renderComponentAsync(ErrorPanel, {
            ...mockDialog(),
            data: {
                time: "2026-01-01",
                method: "GET",
                code: 500,
                path: "/api/test",
                params: "{}",
                response: "Server error",
                request: "{}",
            },
        });
        expect(root.querySelector("table")).toBeTruthy();
        expect(root.textContent).toContain("500");
    });

    test("NoData renders empty state", async () => {
        root = await renderComponentAsync(NoData, { title: "Empty", description: "Nothing here" });
        expect(root.querySelector(".NoData")).toBeTruthy();
        expect(root.textContent).toContain("Nothing here");
    });

    test("NoData mini mode hides icon block", async () => {
        root = await renderComponentAsync(NoData, { mini: true, description: "Mini" });
        expect(root.querySelector("[data-nodata-mini]")).toBeTruthy();
        expect(root.querySelector("b")).toBeNull();
    });

    test("PanelToggle renders title and description", async () => {
        root = await renderComponentAsync(PanelToggle, {
            title: "Section",
            description: "Help text",
            required: true,
        });
        expect(root.textContent).toContain("Section");
        expect(root.textContent).toContain("Help text");
    });

    test("RequiredField renders marker", async () => {
        root = await renderComponentAsync(RequiredField);
        expect(root.querySelector(".RequiredField")).toBeTruthy();
    });

    test("SkeletonRecord renders placeholder blocks", async () => {
        root = await renderComponentAsync(SkeletonRecord, { repeat: 2, variant: true });
        expect(root.querySelectorAll(".vp\\:skeleton").length).toBeGreaterThan(3);
    });

    test("ListSort renders sort control", async () => {
        root = await renderComponentAsync(ListSort, {
            state: collectionState,
            options: [{ value: "name", title: "Name" }],
        });
        expect(root.querySelector("button")).toBeTruthy();
    });

    test("ListFilter renders when filters are allowed", async () => {
        root = await renderComponentAsync(ListFilter, {
            state: collectionState,
            options: [
                {
                    field: "status",
                    allowed: () => true,
                    options: [{ id: "active", name: "Active" }],
                },
            ],
        });
        expect(root.querySelector("button")).toBeTruthy();
    });
});
