import { describe, test, expect, afterEach, beforeEach } from "vitest";
import { mockLoggedInUser } from "../../helpers/mockAuth";
import { setupMockHttp } from "../../helpers/mockHttp";
import { cleanupComponent, renderComponentAsync } from "../../helpers/render";
import { mockDialog } from "../../fixtures/dialog";
import {
    loadBiBoardLight,
    loadConnectionLight,
    loadJobLight,
    loadProductLight,
    loadRoleLight,
    loadThreadLight,
    loadUserLight,
    loadWorkflowLight,
} from "../../fixtures/entities";
import { ProductRecords } from "@modules/products/ProductRecords";
import { ConnectionRecords } from "@modules/connections/ConnectionRecords";
import { JobRecords } from "@modules/jobs/JobRecords";
import { RoleRecords } from "@modules/roles/RoleRecords";
import { UserRecords } from "@modules/users/UserRecords";
import { BIBoardRecords } from "@modules/bi/BIBoardRecords";
import { ThreadRecords } from "@modules/aichats/ThreadRecords";
import { WorkflowOptions } from "@modules/workflows/WorkflowOptions";
import { ThreadOptions } from "@modules/aichats/ThreadOptions";
import { ThoughtBox } from "@modules/aichats/ThoughtBox";
import { ConversationList } from "@modules/aichats/ConversationList";

describe("Record dialog shells", () => {
    let root: HTMLElement | undefined;

    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("ProductRecords opens details tab", async () => {
        root = await renderComponentAsync(ProductRecords, {
            ...mockDialog(),
            entity: loadProductLight(),
            tab: "details",
        });
        expect(root.querySelector(".DialogTabs, .ProductDetails, .vp\\:sh-record-grid")).toBeTruthy();
    });

    test("ConnectionRecords opens details tab", async () => {
        root = await renderComponentAsync(ConnectionRecords, {
            ...mockDialog(),
            entity: loadConnectionLight(),
            tab: "details",
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("JobRecords opens details tab", async () => {
        root = await renderComponentAsync(JobRecords, {
            ...mockDialog(),
            entity: loadJobLight(),
            tab: "details",
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("RoleRecords opens details tab", async () => {
        root = await renderComponentAsync(RoleRecords, {
            ...mockDialog(),
            entity: loadRoleLight(),
            tab: "details",
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("UserRecords opens details tab", async () => {
        root = await renderComponentAsync(UserRecords, {
            ...mockDialog(),
            entity: loadUserLight(),
            tab: "details",
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("BIBoardRecords opens details tab", async () => {
        root = await renderComponentAsync(BIBoardRecords, {
            ...mockDialog(),
            entity: loadBiBoardLight(),
            tab: "details",
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("ThreadRecords opens details tab", async () => {
        root = await renderComponentAsync(ThreadRecords, {
            ...mockDialog(),
            entity: loadThreadLight(),
            tab: "details",
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });
});

describe("Additional module widgets", () => {
    let root: HTMLElement | undefined;

    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("WorkflowOptions renders menu", async () => {
        root = await renderComponentAsync(WorkflowOptions, {
            entity: loadWorkflowLight(),
            callbacks: {},
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("ThreadOptions renders menu", async () => {
        root = await renderComponentAsync(ThreadOptions, {
            entity: loadThreadLight(),
            callbacks: {},
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("ThoughtBox renders reasoning steps", async () => {
        root = await renderComponentAsync(ThoughtBox, {
            thought: {
                steps: [{ title: "Analyzing", flag: "search", html: "<p>Done</p>" }],
            },
            thinking: false,
        });
        expect(root.querySelector(".ThoughtBox")).toBeTruthy();
    });

    test("ConversationList renders prompt message", async () => {
        root = await renderComponentAsync(ConversationList, {
            list: [{ type: "prompt", html: "<p>Hello</p>", hidden: false }],
        });
        expect(root.querySelector(".ConversationList")).toBeTruthy();
    });
});
