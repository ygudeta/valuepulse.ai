import { describe, test, expect, afterEach, beforeEach } from "vitest";
import m from "mithril";
import { $V } from "@core/values";
import { mockLoggedInUser } from "../../helpers/mockAuth";
import { setupMockHttp } from "../../helpers/mockHttp";
import { cleanupComponent, renderComponentAsync } from "../../helpers/render";
import {
    loadBiBoardLight,
    loadBoAdminLight,
    loadBoCompanyLight,
    loadConnectionLight,
    loadExplorerQueryLight,
    loadJobLight,
    loadProductLight,
    loadRoleLight,
    loadThreadLight,
    loadUserLight,
    loadWorkflowLight,
} from "../../fixtures/entities";
import { loadProtoFile } from "../../fixtures/protoLoader";
import { ProductProfile } from "@modules/products/ProductProfile";
import { ConnectionProfile } from "@modules/connections/ConnectionProfile";
import { UserProfile } from "@modules/users/UserProfile";
import { RoleProfile } from "@modules/roles/RoleProfile";
import { JobProfile } from "@modules/jobs/JobProfile";
import { BIBoardProfile } from "@modules/bi/BIBoardProfile";
import { QueryProfile } from "@modules/explorer/QueryProfile";
import { WorkflowProfile } from "@modules/workflows/WorkflowProfile";
import { ThreadProfile } from "@modules/aichats/ThreadProfile";
import { AdminProfile } from "@modules/bo/AdminProfile";
import { CompanyProfile } from "@modules/bo/CompanyProfile";
import { RunProfile } from "@modules/jobs/RunProfile";
import { ProductCondition } from "@modules/products/ProductCondition";
import { ProductCounts } from "@modules/products/ProductCounts";
import { DepartmentProfile } from "@modules/company/DepartmentProfile";
import { PlatformProfile } from "@modules/connections/PlatformProfile";

describe("Entity profile components", () => {
    let root: HTMLElement | undefined;

    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("ProductProfile renders product row", async () => {
        root = await renderComponentAsync(ProductProfile, {
            entity: loadProductLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("ConnectionProfile renders connection row", async () => {
        root = await renderComponentAsync(ConnectionProfile, {
            entity: loadConnectionLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("UserProfile renders user row", async () => {
        root = await renderComponentAsync(UserProfile, {
            entity: loadUserLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("RoleProfile renders role row", async () => {
        root = await renderComponentAsync(RoleProfile, {
            entity: loadRoleLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("JobProfile renders job row", async () => {
        root = await renderComponentAsync(JobProfile, {
            entity: loadJobLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("BIBoardProfile renders board row", async () => {
        root = await renderComponentAsync(BIBoardProfile, {
            entity: loadBiBoardLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("QueryProfile renders query row", async () => {
        root = await renderComponentAsync(QueryProfile, {
            entity: loadExplorerQueryLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("WorkflowProfile renders workflow row", async () => {
        root = await renderComponentAsync(WorkflowProfile, {
            entity: loadWorkflowLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("ThreadProfile renders thread row", async () => {
        root = await renderComponentAsync(ThreadProfile, {
            entity: loadThreadLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("AdminProfile renders admin row", async () => {
        root = await renderComponentAsync(AdminProfile, {
            entity: loadBoAdminLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("CompanyProfile renders company row", async () => {
        root = await renderComponentAsync(CompanyProfile, {
            entity: loadBoCompanyLight(),
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("RunProfile shows the run status, with its stats table on hover", async () => {
        const job = loadProtoFile("jobs.document.json") as VPTypeJobs.JobFull;
        root = await renderComponentAsync(RunProfile, { run: job.runs[0], mode: "list" });
        // the status icon is the anchor; the stats table lives in the hover popover
        const anchor = root.querySelector("[data-run-status]");
        expect(anchor).toBeTruthy();
        const hover = new Event("pointerenter", { bubbles: true }) as Event & { pointerType?: string };
        Object.defineProperty(hover, "pointerType", { value: "mouse" });
        anchor!.dispatchEvent(hover);
        const popover = [...$V.floatings.list.values()].pop() as any;
        expect(popover).toBeTruthy();
        const box = document.createElement("div");
        m.render(box, popover.attributes.content);
        expect(box.querySelector("[data-list-stats]")).toBeTruthy();
        expect(box.textContent).toContain(job.runs[0].name);
    });

    test("ProductCondition renders status badge", async () => {
        root = await renderComponentAsync(ProductCondition, { entity: loadProductLight() });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("ProductCounts renders KPI chips", async () => {
        root = await renderComponentAsync(ProductCounts, { entity: loadProductLight() });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("DepartmentProfile renders department row", async () => {
        const product = loadProductLight();
        root = await renderComponentAsync(DepartmentProfile, {
            entity: product.department!,
            profile: { link: false, tooltip: false },
        });
        expect(root.querySelector(".vp\\:sh-row-profile")).toBeTruthy();
    });

    test("PlatformProfile renders platform row", async () => {
        root = await renderComponentAsync(PlatformProfile, {
            entity: loadConnectionLight().platform,
            profile: { link: false, tooltip: false },
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });
});
