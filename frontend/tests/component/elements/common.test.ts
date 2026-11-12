import { describe, test, expect, afterEach, beforeEach } from "vitest";
import { $U } from "@core/utilities";
import { mockLoggedInUser } from "../../helpers/mockAuth";
import { setupMockHttp } from "../../helpers/mockHttp";
import { cleanupComponent, renderComponentAsync } from "../../helpers/render";
import { ListSearch } from "@elements/ListSearch";
import { ListPaginate } from "@elements/ListPaginate";
import { SkeletonTable } from "@elements/SkeletonTable";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FormInput } from "@elements/FormInput";
import { FormToggle } from "@elements/FormToggle";
import { ToastMessage } from "@elements/ToastMessage";
import { PagePlaceholder } from "@elements/PagePlaceholder";

describe("Shared elements render", () => {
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

    test("ListSearch renders with collection state", async () => {
        root = await renderComponentAsync(ListSearch, { state: collectionState, field: "q" });
        expect(root.querySelector("[data-list-search], input")).toBeTruthy();
    });

    test("ListPaginate renders with collection state", async () => {
        root = await renderComponentAsync(ListPaginate, { state: collectionState });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("SkeletonTable renders rows", async () => {
        root = await renderComponentAsync(SkeletonTable, { rows: 3, cols: 4 });
        expect(root.querySelector("table, .SkeletonTable")).toBeTruthy();
    });

    test("EntityAvatar renders figure", async () => {
        root = await renderComponentAsync(EntityAvatar, { symbol: "vp:i-[hugeicons--test-tube-01]" });
        expect(root.querySelector(".EntityAvatar")).toBeTruthy();
    });

    test("FormInput renders control", async () => {
        root = await renderComponentAsync(FormInput, {
            target: { name: "" },
            field: "name",
            title: "Name",
        });
        expect(root.querySelector(".FormControl input")).toBeTruthy();
    });

    test("FormToggle renders", async () => {
        root = await renderComponentAsync(FormToggle, {
            target: { active: true },
            field: "active",
            label: "Active",
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("ToastMessage renders message", async () => {
        root = await renderComponentAsync(ToastMessage, { message: "Saved", type: "success" });
        expect(root.textContent).toContain("Saved");
    });

    test("PagePlaceholder renders description", async () => {
        root = await renderComponentAsync(PagePlaceholder, {
            title: "Title",
            description: "Details",
        });
        expect(root.textContent).toContain("Details");
    });
});
