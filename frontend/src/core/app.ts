import m from "mithril";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import { $U } from "@core/utilities";
import { setupSQLAutocomplete } from "@core/sql";
import { TestPage } from "@modules/test/TestPage";
import { JobsList } from "@modules/jobs/JobsList";
import { HomePage } from "@modules/home/HomePage";
import { AuthPage } from "@modules/auth/AuthPage";
import { AdminsList } from "@modules/bo/AdminsList";
import { TenantUsage } from "@modules/bo/TenantUsage";
import { BillingPage } from "@modules/bo/BillingPage";
import { RolesList } from "@modules/roles/RolesList";
import { UsersList } from "@modules/users/UsersList";
import { BIBoardView } from "@modules/bi/BIBoardView";
import { BIBoardsList } from "@modules/bi/BIBoardsList";
import { ThreadsList } from "@modules/aichats/ThreadsList";
import { CompaniesList } from "@modules/bo/CompaniesList";
import { useCtrlKQuickSearch } from "@elements/QuickSearch";
import { ProductsList } from "@modules/products/ProductsList";
import { AppPage } from "@modules/products/AppBuilder";
import { AIModelsPage } from "@modules/aimodels/AIModelsPage";
import { AiUsagePage } from "@modules/aimodels/AiUsagePage";
import { SystemHealthPage } from "@modules/systemhealth/SystemHealthPage";
import { ExplorerPage } from "@modules/explorer/ExplorerPage";
import { DecisionIqPage } from "@modules/decisioniq/DecisionIqPage";
import { AccessManagementPage } from "@modules/access/AccessManagementPage";
import { ApprovalsPage } from "@modules/approvals/ApprovalsPage";
import { NotificationsPage } from "@modules/notifications/NotificationsPage";
import { CompanyUpdate } from "@modules/company/CompanyUpdate";
import { WorkflowsList } from "@modules/workflows/WorkflowsList";
import { EfficiencyPage } from "@modules/efficiency/EfficiencyPage";
import { GovernancePage } from "@modules/governance/GovernancePage";
import { SandboxesPage } from "@modules/sandboxes/SandboxesPage";
import { ConnectionsList } from "@modules/connections/ConnectionsList";
import { RepositoriesPage } from "@modules/repositories/RepositoriesPage";
import { WorkIqPage } from "@modules/workiq/WorkIqPage";
import { InboxPage, MyWorkPage, WorkPage } from "@modules/work/WorkPage";
import { installWorkShortcuts } from "@modules/work/global";
import { WorkProfile } from "@modules/work/WorkProfile";
import { AgentWorkPage } from "@modules/work/AgentWorkPage";
import { AgentProfilePage } from "@modules/work/AgentProfilePage";
import { CollabPage } from "@modules/collab/CollabPage";
import { WorkIqEditor } from "@modules/workiq/WorkIqEditor";
import { workIqFileRoute } from "@modules/workiq/workiqRoute";
import { WorkIqPublic } from "@modules/workiq/WorkIqPublic";
import { WikiPage } from "@modules/workiq/WikiPage";
import { AgentMemoryPage, CodeDrawingPage, CodeMapsPage } from "@modules/workiq/AgentKnowledge";
import { MfaPage } from "@modules/auth/MfaPage";
import { HelpPage } from "@modules/help/HelpPage";
import { McpApprovalsPage } from "@modules/access/McpApprovalsPage";
import { AgentToolsReferencePage } from "@modules/access/AgentToolsReferencePage";

await $U.bootstrapSQLColorizer();
setupSQLAutocomplete();
$U.theme.monaco();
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
