import { describe, test, expect } from "vitest";
import m from "mithril";
import { $V } from "@core/values";
import { $U } from "@core/utilities";
import { HomePage } from "@modules/home/HomePage";
import { AuthPage } from "@modules/auth/AuthPage";
import { ProductsList } from "@modules/products/ProductsList";
import { UsersList } from "@modules/users/UsersList";
import { ExplorerPage } from "@modules/explorer/ExplorerPage";
import { JobsList } from "@modules/jobs/JobsList";
import { BIBoardsList } from "@modules/bi/BIBoardsList";
import { RolesList } from "@modules/roles/RolesList";
import { WorkflowsList } from "@modules/workflows/WorkflowsList";
import { ConnectionsList } from "@modules/connections/ConnectionsList";
import { CompaniesList } from "@modules/bo/CompaniesList";
import { AdminsList } from "@modules/bo/AdminsList";
import { PageWrapper } from "@elements/PageWrapper";
import { PagePlaceholder } from "@elements/PagePlaceholder";

const pageComponents = [
    ["HomePage", HomePage],
    ["AuthPage", AuthPage],
    ["ProductsList", ProductsList],
    ["UsersList", UsersList],
    ["ExplorerPage", ExplorerPage],
    ["JobsList", JobsList],
    ["BIBoardsList", BIBoardsList],
    ["RolesList", RolesList],
    ["WorkflowsList", WorkflowsList],
    ["ConnectionsList", ConnectionsList],
    ["CompaniesList", CompaniesList],
    ["AdminsList", AdminsList],
] as const;

describe("Route module components", () => {
    test.each(pageComponents)("%s is a valid Mithril component", (_name, component) => {
        const vnode = m(component as m.ComponentTypes);
        expect(vnode.tag).toBe(component);
    });
});

describe("Shared element components", () => {
    test("PageWrapper renders as component", () => {
        const vnode = m(PageWrapper);
        expect(vnode.tag).toBe(PageWrapper);
    });

    test("PagePlaceholder renders as component", () => {
        const vnode = m(PagePlaceholder);
        expect(vnode.tag).toBe(PagePlaceholder);
    });
});

describe("Route resolver factory", () => {
    test("resolve returns onmatch handler for module", () => {
        const resolved = $U.routes.resolve(HomePage, "Home");
        expect(resolved.onmatch).toBeTypeOf("function");

        const module = resolved.onmatch({}, "/", $V.routes.list.home);
        expect(module).toBe(HomePage);
        expect(document.title).toContain("Home");
    });

    test("onmatch clears dialogs and floatings", () => {
        $V.dialogs.list.set("d1", { component: HomePage, attributes: {} });
        $V.floatings.list.set("f1", { children: new Set(), component: HomePage, attributes: {} });

        const resolved = $U.routes.resolve(ProductsList, "Products");
        resolved.onmatch({}, "/products", $V.routes.list.products);

        expect($V.dialogs.list.size).toBe(0);
        expect($V.floatings.list.size).toBe(0);
        expect($V.routes.resolved.route).toBe($V.routes.list.products);
    });
});
