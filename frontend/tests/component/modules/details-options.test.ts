import { describe, test, expect, afterEach, beforeEach } from "vitest";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { mockLoggedInUser } from "../../helpers/mockAuth";
import { setupMockHttp } from "../../helpers/mockHttp";
import { cleanupComponent, renderComponentAsync } from "../../helpers/render";
import { mockDialog } from "../../fixtures/dialog";
import {
    loadConnectionLight,
    loadJobLight,
    loadProductLight,
} from "../../fixtures/entities";
import { ProductDetails } from "@modules/products/ProductDetails";
import { ConnectionDetails } from "@modules/connections/ConnectionDetails";
import { JobDetails } from "@modules/jobs/JobDetails";
import { SystemInfo } from "@modules/system/SystemInfo";
import { SystemPrivacy } from "@modules/system/SystemPrivacy";
import { ProductOptions } from "@modules/products/ProductOptions";
import { ConnectionOptions } from "@modules/connections/ConnectionOptions";
import { BIBoardOptions } from "@modules/bi/BIBoardOptions";
import { RoleOptions } from "@modules/roles/RoleOptions";
import { UserOptions } from "@modules/users/UserOptions";
import { JobOptions } from "@modules/jobs/JobOptions";
import { QueryOptions } from "@modules/explorer/QueryOptions";
import { loadBiBoardLight, loadExplorerQueryLight, loadRoleLight, loadUserLight } from "../../fixtures/entities";

describe("Record detail panels", () => {
    let root: HTMLElement | undefined;

    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("ProductDetails renders loaded product record", async () => {
        const entity = loadProductLight();
        const state = $U.http.document<VPTypeProducts.CompoundFull>({
            path: $V.api.endpoints.products.document,
            params: { id: entity.id },
        });
        const ontology = $U.http.document({
            path: $V.api.endpoints.products.ontology,
            params: { id: entity.id },
        });
        await Promise.all([state.get(), ontology.get()]);
        root = await renderComponentAsync(ProductDetails, {
            entity,
            state,
            dialog: mockDialog({ _screen: { max: true } }),
            extras: { ontology },
        });
        expect(root.querySelector(".ProductDetails, .vp\\:sh-record-grid")).toBeTruthy();
        expect(root.textContent).toMatch(/Youth Anti-Vape|Tracks digital/i);
    });

    test("ConnectionDetails renders connection record", async () => {
        const entity = loadConnectionLight();
        const state = $U.http.document<VPTypeConnections.ConnectionFull>({
            path: $V.api.endpoints.connections.document,
            params: { id: entity.id },
        });
        const platformsState = $U.http.collection<VPTypeEnums.SupportedPlatform>({
            path: $V.api.endpoints.enums.platforms,
        });
        const authenticationsState = $U.http.collection<VPTypeEnums.Authentication>({
            path: $V.api.endpoints.enums.authentications,
        });
        await Promise.all([state.get(), platformsState.get(), authenticationsState.get()]);
        root = await renderComponentAsync(ConnectionDetails, {
            entity,
            state,
            dialog: mockDialog(),
            extras: { platformsState, authenticationsState },
        });
        expect(root.textContent).toMatch(/Redshift|analytics/i);
    });

    test("JobDetails renders job runs and schedule", async () => {
        const entity = loadJobLight();
        const state = $U.http.document<VPTypeJobs.JobFull>({
            path: $V.api.endpoints.jobs.document,
            params: { id: entity.id },
        });
        await state.get();
        root = await renderComponentAsync(JobDetails, {
            entity,
            state,
            dialog: mockDialog(),
        });
        expect(root.querySelector(".JobDetails")).toBeTruthy();
        expect(root.textContent).toMatch(/Audit Trail|Cloud Data|run/i);
    });
});

describe("System dialogs", () => {
    let root: HTMLElement | undefined;

    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("SystemInfo renders platform stats", async () => {
        root = await renderComponentAsync(SystemInfo, mockDialog());
        expect(root.querySelector(".SystemInfo")).toBeTruthy();
    });

    test("SystemPrivacy renders privacy content", async () => {
        root = await renderComponentAsync(SystemPrivacy, mockDialog());
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });
});

describe("Entity options menus", () => {
    let root: HTMLElement | undefined;

    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("ProductOptions renders action menu", async () => {
        root = await renderComponentAsync(ProductOptions, {
            entity: loadProductLight(),
            callbacks: {},
        });
        expect(root.querySelector("button, .vp\\:btn")).toBeTruthy();
    });

    test("ConnectionOptions renders action menu", async () => {
        root = await renderComponentAsync(ConnectionOptions, {
            entity: loadConnectionLight(),
            callbacks: {},
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("BIBoardOptions renders action menu", async () => {
        root = await renderComponentAsync(BIBoardOptions, {
            entity: loadBiBoardLight(),
            callbacks: {},
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("RoleOptions renders action menu", async () => {
        root = await renderComponentAsync(RoleOptions, {
            entity: loadRoleLight(),
            callbacks: {},
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("UserOptions renders action menu", async () => {
        root = await renderComponentAsync(UserOptions, {
            entity: loadUserLight(),
            callbacks: {},
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("JobOptions renders action menu", async () => {
        root = await renderComponentAsync(JobOptions, {
            entity: loadJobLight(),
            callbacks: {},
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });

    test("QueryOptions renders action menu", async () => {
        root = await renderComponentAsync(QueryOptions, {
            entity: loadExplorerQueryLight(),
            callbacks: {},
        });
        expect(root.innerHTML.length).toBeGreaterThan(0);
    });
});
