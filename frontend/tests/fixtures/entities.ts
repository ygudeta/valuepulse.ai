import { loadProtoFile } from "./protoLoader";

function first<T>(filename: string): T {
    const payload = loadProtoFile(filename);
    if (Array.isArray(payload)) return payload[0] as T;
    return payload as T;
}

export function loadProductLight() {
    return first<VPTypeProducts.CompoundLight>("products.collection.json");
}

export function loadProductFull() {
    return loadProtoFile("products.document.asset.json") as VPTypeProducts.CompoundFull;
}

export function loadConnectionLight() {
    return first<VPTypeConnections.ConnectionLight>("connections.collection.json");
}

export function loadConnectionFull() {
    return loadProtoFile("connections.document.json") as VPTypeConnections.ConnectionFull;
}

export function loadUserLight() {
    return first<VPTypeUsers.UserLight>("users.collection.json");
}

export function loadRoleLight() {
    return first<VPTypeRoles.RoleLight>("roles.collection.json");
}

export function loadJobLight() {
    return first<VPTypeJobs.JobLight>("jobs.collection.json");
}

export function loadBiBoardLight() {
    return first<VPTypeBI.BoardLight>("bi.collection.json");
}

export function loadWorkflowLight() {
    return first<VPTypeWorkflows.WorkflowLight>("workflows.collection.json");
}

export function loadThreadLight() {
    return first<VPTypeAIChats.ThreadLight>("threads.collection.json");
}

export function loadExplorerQueryLight() {
    return first<VPTypeExplorer.Query>("explorer.collection.json");
}

export function loadBoCompanyLight() {
    return first<VPTypeBO.Company>("bo.companies.json");
}

export function loadBoAdminLight() {
    return first<VPTypeBO.Admin>("bo.admins.json");
}
