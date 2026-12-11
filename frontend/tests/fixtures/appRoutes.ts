import type { ComponentTypes } from "mithril";
import { $V } from "@core/values";
import { TestPage } from "@modules/test/TestPage";
import { JobsList } from "@modules/jobs/JobsList";
import { HomePage } from "@modules/home/HomePage";
import { AuthPage } from "@modules/auth/AuthPage";
import { AdminsList } from "@modules/bo/AdminsList";
import { RolesList } from "@modules/roles/RolesList";
import { UsersList } from "@modules/users/UsersList";
import { BIBoardView } from "@modules/bi/BIBoardView";
import { BIBoardsList } from "@modules/bi/BIBoardsList";
import { ThreadsList } from "@modules/aichats/ThreadsList";
import { CompaniesList } from "@modules/bo/CompaniesList";
import { ProductsList } from "@modules/products/ProductsList";
import { AIModelsPage } from "@modules/aimodels/AIModelsPage";
import { ExplorerPage } from "@modules/explorer/ExplorerPage";
import { CompanyUpdate } from "@modules/company/CompanyUpdate";
import { WorkflowsList } from "@modules/workflows/WorkflowsList";
import { EfficiencyPage } from "@modules/efficiency/EfficiencyPage";
import { GovernancePage } from "@modules/governance/GovernancePage";
import { ConnectionsList } from "@modules/connections/ConnectionsList";
import { RepositoriesPage } from "@modules/repositories/RepositoriesPage";

export type RouteAuthMode = "logged-in" | "logged-out";

export type AppRouteDef = {
    name: string;
    route: string;
    component: ComponentTypes;
    /** Primary CSS class expected after render (when logged in). */
    className?: string;
    auth?: RouteAuthMode;
    prepare?: () => void;
};

/** Mirrors `src/core/app.ts` route registration. */
export const APP_ROUTES: AppRouteDef[] = [
    { name: "Auth", route: $V.routes.list.auth, component: AuthPage, className: "AuthPage", auth: "logged-out" },
    { name: "BO Companies", route: $V.routes.list.boCompanies, component: CompaniesList, className: "CompaniesList" },
    { name: "BO Admins", route: $V.routes.list.boAdmins, component: AdminsList, className: "AdminsList" },
    { name: "Home", route: $V.routes.list.home, component: HomePage, className: "HomePage" },
    { name: "Jobs", route: $V.routes.list.jobs, component: JobsList, className: "JobsList" },
    { name: "Test", route: $V.routes.list.test, component: TestPage, className: "TestPage" },
    { name: "BI Boards", route: $V.routes.list.bi, component: BIBoardsList, className: "BIBoardsList" },
    { name: "Roles", route: $V.routes.list.roles, component: RolesList, className: "RolesList" },
    { name: "Users", route: $V.routes.list.users, component: UsersList, className: "UsersList" },
    {
        name: "BI Board",
        route: $V.routes.list.biboard,
        component: BIBoardView,
        className: "BIBoardView",
        prepare: () => {
            $V.routes.resolved.route = $V.routes.list.biboard;
            $V.routes.resolved.path = "/bi/demo-board";
            $V.routes.resolved.args = { id: "demo-board" };
        },
    },
    { name: "Threads", route: $V.routes.list.threads, component: ThreadsList, className: "ThreadsList" },
    { name: "Company", route: $V.routes.list.company, component: CompanyUpdate, className: "CompanyUpdate" },
    { name: "Explorer", route: $V.routes.list.explorer, component: ExplorerPage, className: "ExplorerPage" },
    { name: "Products", route: $V.routes.list.products, component: ProductsList, className: "ProductsList" },
    { name: "AI Models", route: $V.routes.list.aimodels, component: AIModelsPage, className: "AIModelsPage" },
    { name: "Workflows", route: $V.routes.list.workflows, component: WorkflowsList, className: "WorkflowsList" },
    {
        name: "Efficiency",
        route: $V.routes.list.efficiency,
        component: EfficiencyPage,
        className: "EfficiencyPage",
    },
    {
        name: "Governance (redirects to Access management → Access risk)",
        route: $V.routes.list.governance,
        component: GovernancePage,
        className: "GovernanceRedirect",
    },
    {
        name: "Connections",
        route: $V.routes.list.connections,
        component: ConnectionsList,
        className: "ConnectionsList",
    },
    {
        name: "Repositories",
        route: $V.routes.list.repositories,
        component: RepositoriesPage,
        className: "RepositoriesPage",
    },
];
