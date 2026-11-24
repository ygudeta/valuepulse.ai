import { describe, test, expect } from "vitest";
import { $V } from "@core/values";

/** Mirrors route registration in src/core/app.ts without bootstrapping the SPA. */
const APP_ROUTE_MODULES = {
    [$V.routes.list.auth]: "AuthPage",
    [$V.routes.list.boCompanies]: "CompaniesList",
    [$V.routes.list.boAdmins]: "AdminsList",
    [$V.routes.list.home]: "HomePage",
    [$V.routes.list.jobs]: "JobsList",
    [$V.routes.list.test]: "TestPage",
    [$V.routes.list.bi]: "BIBoardsList",
    [$V.routes.list.roles]: "RolesList",
    [$V.routes.list.users]: "UsersList",
    [$V.routes.list.biboard]: "BIBoardView",
    [$V.routes.list.threads]: "ThreadsList",
    [$V.routes.list.company]: "CompanyUpdate",
    [$V.routes.list.explorer]: "ExplorerPage",
    [$V.routes.list.products]: "ProductsList",
    [$V.routes.list.aimodels]: "AIModelsPage",
    [$V.routes.list.workflows]: "WorkflowsList",
    [$V.routes.list.efficiency]: "EfficiencyPage",
    [$V.routes.list.governance]: "GovernancePage",
    [$V.routes.list.connections]: "ConnectionsList",
    [$V.routes.list.repositories]: "RepositoriesPage",
} as const;

describe("Application route map", () => {
    test("registers all primary modules", () => {
        expect(Object.keys(APP_ROUTE_MODULES).length).toBeGreaterThanOrEqual(20);
    });

    test("uses unique route paths", () => {
        const paths = Object.keys(APP_ROUTE_MODULES);
        expect(new Set(paths).size).toBe(paths.length);
    });

    test("includes parameterized BI board route", () => {
        expect(APP_ROUTE_MODULES[$V.routes.list.biboard]).toBe("BIBoardView");
        expect($V.routes.list.biboard).toContain(":id");
    });
});

describe("Prototype API data endpoints", () => {
    const endpoints = $V.api.prototype;

    test("serve static JSON for core entities", () => {
        expect(endpoints.users.collection).toMatch(/\.json$/);
        expect(endpoints.products.collection).toMatch(/\.json$/);
        expect(endpoints.roles.collection).toMatch(/\.json$/);
        expect(endpoints.workflows.collection).toMatch(/\.json$/);
    });

    test("expose enum reference data", () => {
        expect(endpoints.enums.permissions).toMatch(/enums\.permissions\.json$/);
        expect(endpoints.enums.platforms).toMatch(/enums\.platforms\.json$/);
    });

    test("define repository and explorer endpoints", () => {
        expect(endpoints.repository.collection).toBeTruthy();
        expect(endpoints.explorer.collection).toBeTruthy();
        expect(endpoints.repository.lineage).toBeTruthy();
    });
});

describe("Environment endpoint switching", () => {
    test("endpoints accessor follows current environment", () => {
        const original = $V.api.current;
        $V.api.current = "staging";
        expect($V.api.endpoints.root).toBe($V.api.staging.root);
        $V.api.current = "production";
        expect($V.api.endpoints.root).toBe($V.api.production.root);
        $V.api.current = original;
    });
});
