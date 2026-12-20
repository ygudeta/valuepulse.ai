import m from "mithril";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import { $U } from "@core/utilities";
import { lazyPage } from "@core/lazyPage";
import { useCtrlKQuickSearch } from "@elements/QuickSearch";
import { installWorkShortcuts } from "@modules/work/global";
import { workIqFileRoute } from "@modules/workiq/workiqRoute";

/**
 * Every screen is its own script, downloaded when it is first opened (the editors, charts and grid come with the
 * screens that use them). Each screen is wrapped once and shared between its routes.
 */
const TestPage = lazyPage(() => import("@modules/test/TestPage").then((x) => x.TestPage));
const JobsList = lazyPage(() => import("@modules/jobs/JobsList").then((x) => x.JobsList));
const HomePage = lazyPage(() => import("@modules/home/HomePage").then((x) => x.HomePage));
const AuthPage = lazyPage(() => import("@modules/auth/AuthPage").then((x) => x.AuthPage));
const AdminsList = lazyPage(() => import("@modules/bo/AdminsList").then((x) => x.AdminsList));
const TenantUsage = lazyPage(() => import("@modules/bo/TenantUsage").then((x) => x.TenantUsage));
const BillingPage = lazyPage(() => import("@modules/bo/BillingPage").then((x) => x.BillingPage));
const RolesList = lazyPage(() => import("@modules/roles/RolesList").then((x) => x.RolesList));
const UsersList = lazyPage(() => import("@modules/users/UsersList").then((x) => x.UsersList));
const BIBoardView = lazyPage(() => import("@modules/bi/BIBoardView").then((x) => x.BIBoardView));
const BIBoardsList = lazyPage(() => import("@modules/bi/BIBoardsList").then((x) => x.BIBoardsList));
const ThreadsList = lazyPage(() => import("@modules/aichats/ThreadsList").then((x) => x.ThreadsList));
const CompaniesList = lazyPage(() => import("@modules/bo/CompaniesList").then((x) => x.CompaniesList));
const ProductsList = lazyPage(() => import("@modules/products/ProductsList").then((x) => x.ProductsList));
const AppPage = lazyPage(() => import("@modules/products/AppBuilder").then((x) => x.AppPage));
const AIModelsPage = lazyPage(() => import("@modules/aimodels/AIModelsPage").then((x) => x.AIModelsPage));
const AiUsagePage = lazyPage(() => import("@modules/aimodels/AiUsagePage").then((x) => x.AiUsagePage));
const SystemHealthPage = lazyPage(() => import("@modules/systemhealth/SystemHealthPage").then((x) => x.SystemHealthPage));
const ExplorerPage = lazyPage(() => import("@modules/explorer/ExplorerPage").then((x) => x.ExplorerPage));
const DecisionIqPage = lazyPage(() => import("@modules/decisioniq/DecisionIqPage").then((x) => x.DecisionIqPage));
const AccessManagementPage = lazyPage(() => import("@modules/access/AccessManagementPage").then((x) => x.AccessManagementPage));
const ApprovalsPage = lazyPage(() => import("@modules/approvals/ApprovalsPage").then((x) => x.ApprovalsPage));
const NotificationsPage = lazyPage(() => import("@modules/notifications/NotificationsPage").then((x) => x.NotificationsPage));
const CompanyUpdate = lazyPage(() => import("@modules/company/CompanyUpdate").then((x) => x.CompanyUpdate));
const WorkflowsList = lazyPage(() => import("@modules/workflows/WorkflowsList").then((x) => x.WorkflowsList));
const EfficiencyPage = lazyPage(() => import("@modules/efficiency/EfficiencyPage").then((x) => x.EfficiencyPage));
const GovernancePage = lazyPage(() => import("@modules/governance/GovernancePage").then((x) => x.GovernancePage));
const SandboxesPage = lazyPage(() => import("@modules/sandboxes/SandboxesPage").then((x) => x.SandboxesPage));
const ConnectionsList = lazyPage(() => import("@modules/connections/ConnectionsList").then((x) => x.ConnectionsList));
const RepositoriesPage = lazyPage(() => import("@modules/repositories/RepositoriesPage").then((x) => x.RepositoriesPage));
const WorkIqPage = lazyPage(() => import("@modules/workiq/WorkIqPage").then((x) => x.WorkIqPage));
const WorkPage = lazyPage(() => import("@modules/work/WorkPage").then((x) => x.WorkPage));
const MyWorkPage = lazyPage(() => import("@modules/work/WorkPage").then((x) => x.MyWorkPage));
const InboxPage = lazyPage(() => import("@modules/work/WorkPage").then((x) => x.InboxPage));
const WorkProfile = lazyPage(() => import("@modules/work/WorkProfile").then((x) => x.WorkProfile));
const AgentWorkPage = lazyPage(() => import("@modules/work/AgentWorkPage").then((x) => x.AgentWorkPage));
const AgentProfilePage = lazyPage(() => import("@modules/work/AgentProfilePage").then((x) => x.AgentProfilePage));
const CollabPage = lazyPage(() => import("@modules/collab/CollabPage").then((x) => x.CollabPage));
const WorkIqEditor = lazyPage(() => import("@modules/workiq/WorkIqEditor").then((x) => x.WorkIqEditor));
const WorkIqPublic = lazyPage(() => import("@modules/workiq/WorkIqPublic").then((x) => x.WorkIqPublic));
const WikiPage = lazyPage(() => import("@modules/workiq/WikiPage").then((x) => x.WikiPage));
const AgentMemoryPage = lazyPage(() => import("@modules/workiq/AgentKnowledge").then((x) => x.AgentMemoryPage));
const CodeDrawingPage = lazyPage(() => import("@modules/workiq/AgentKnowledge").then((x) => x.CodeDrawingPage));
const CodeMapsPage = lazyPage(() => import("@modules/workiq/AgentKnowledge").then((x) => x.CodeMapsPage));
const MfaPage = lazyPage(() => import("@modules/auth/MfaPage").then((x) => x.MfaPage));
const HelpPage = lazyPage(() => import("@modules/help/HelpPage").then((x) => x.HelpPage));
const McpApprovalsPage = lazyPage(() => import("@modules/access/McpApprovalsPage").then((x) => x.McpApprovalsPage));
const AgentToolsReferencePage = lazyPage(() => import("@modules/access/AgentToolsReferencePage").then((x) => x.AgentToolsReferencePage));

$U.theme.set();
$U.events.set(["click", "keydown", "pointerover"], $V.events).attach();
$U.events.set(["pointermove", "pointerup"], $V.events, undefined, undefined, false, false).attach();
$U.dialog.useEscapeKey();
useCtrlKQuickSearch();
installWorkShortcuts();

m.route.prefix = "";
const routes = $V.routes.list,
    resolve = $U.routes.resolve;

m.route(document.body, routes.home, {
    /** Public Facing */
    [routes.auth]: resolve(AuthPage, $L.l685),
    [routes.mfa]: resolve(MfaPage, $L.l5461),
    [routes.workiqpublic]: resolve(WorkIqPublic, $L.l1947),
    /** Back Office (Management) */
    [routes.boCompanies]: resolve(CompaniesList, $L.l742),
    [routes.boAdmins]: resolve(AdminsList, $L.l743),
    [routes.boUsage]: resolve(TenantUsage, $L.l5586),
    [routes.boBilling]: resolve(BillingPage, $L.l5621),
    /** Client Facing */
    [routes.home]: resolve(HomePage, $L.l467),
    [routes.jobs]: resolve(JobsList, $L.l016),
    [routes.test]: resolve(TestPage, $L.l048),
    [routes.bi]: resolve(BIBoardsList, $L.l008),
    [routes.roles]: resolve(RolesList, $L.l036),
    [routes.approvals]: resolve(ApprovalsPage, "Approvals"),
    /** Sharing that an outside AI client (MCP) asked for, waiting for its owner (before /approvals/:id, which would match it) */
    "/approvals/sharing": resolve(McpApprovalsPage, "Sharing approvals"),
    [routes.approvalsitem]: resolve(ApprovalsPage, "Approvals"),
    /** The short API reference of the agent tool set (MCP and REST), generated from the endpoint's own catalogue */
    "/developers/agent-tools": resolve(AgentToolsReferencePage, "Agent tools"),
    [routes.notifications]: resolve(NotificationsPage, "Notifications"),
    [routes.access]: resolve(AccessManagementPage, $L.l4395),
    [routes.accesssection]: resolve(AccessManagementPage, $L.l4395),
    [routes.accessitem]: resolve(AccessManagementPage, $L.l4395),
    [routes.users]: resolve(UsersList, $L.l037),
    // before biboard: "agent-work" is a built-in dashboard, not a board id
    [routes.agentwork]: resolve(AgentWorkPage, "Agent work"),
    [routes.agentprofile]: resolve(AgentProfilePage, "Agent"),
    [routes.biboard]: resolve(BIBoardView, $L.l593),
    [routes.threads]: resolve(ThreadsList, $L.l018),
    [routes.company]: resolve(CompanyUpdate, $L.l035),
    [routes.explorer]: resolve(ExplorerPage, $L.l010),
    [routes.decisioniq]: resolve(DecisionIqPage, $L.l3723),
    [routes.decisioniqproduct]: resolve(DecisionIqPage, $L.l3723),
    [routes.decisioniqscenario]: resolve(DecisionIqPage, $L.l3723),
    [routes.app]: resolve(AppPage, "App"),
    [routes.products]: resolve(ProductsList, $L.l006),
    [routes.productsitem]: resolve(ProductsList, $L.l006),
    [routes.aimodels]: resolve(AIModelsPage, $L.l034),
    [routes.aiusage]: resolve(AiUsagePage, "AI usage"),
    [routes.systemhealth]: resolve(SystemHealthPage, "System health"),
    [routes.workflows]: resolve(WorkflowsList, $L.l014),
    [routes.efficiency]: resolve(EfficiencyPage, $L.l611),
    [routes.governance]: resolve(GovernancePage, $L.l020),
    [routes.sandboxes]: resolve(SandboxesPage, "Sandboxes"),
    [routes.sandboxesitem]: resolve(SandboxesPage, "Sandbox"),
    [routes.connections]: resolve(ConnectionsList, $L.l033),
    [routes.repositories]: resolve(RepositoriesPage, $L.l613),
    [routes.collab]: resolve(CollabPage, "CollabIQ"),
    [routes.collabapp]: resolve(CollabPage, "CollabIQ"),
    [routes.collabitem]: resolve(CollabPage, "CollabIQ"),
    [routes.work]: resolve(WorkPage, "Work"),
    [routes.workmy]: resolve(MyWorkPage, "My work"),
    [routes.workinbox]: resolve(InboxPage, "Inbox"),
    [routes.workprofile]: resolve(WorkProfile, "Work profile"),
    // Work moved into WorkIQ: an old address keeps its project and item
    [routes.workold]: { onmatch: (args: Record<string, string>) => void m.route.set(routes.work, args, { replace: true }) },
    [routes.workiq]: resolve(WorkIqPage, $L.l1947),
    [routes.workiqfile]: workIqFileRoute(WorkIqEditor, $L.l1947),
    [routes.wiki]: resolve(WikiPage, $L.l2322),
    [routes.wikipage]: resolve(WikiPage, $L.l2322),
    [routes.workiqmemory]: resolve(AgentMemoryPage, "Agent memory"),
    [routes.workiqmemorynote]: resolve(AgentMemoryPage, "Agent memory"),
    [routes.workiqcodemaps]: resolve(CodeMapsPage, "Code maps"),
    [routes.workiqcodemap]: resolve(CodeMapsPage, "Code maps"),
    [routes.workiqdrawing]: resolve(CodeDrawingPage, "Drawing"),
    /** Help & docs (everyone signed in) */
    [routes.help]: resolve(HelpPage, $L.l6550),
    [routes.helppage]: resolve(HelpPage, $L.l6550),
});

//For debug
Object.assign(window, {
    m,
    $V,
    $U,
});
