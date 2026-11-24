namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>Maps <see cref="ResourceGrantKinds"/> + grant CRUD to governance JWT keys (same strings as <c>GovernancePermissionDictionary</c>).</summary>
internal static class ResourceGrantManageAuthorization
{
    internal enum Operation
    {
        List,
        Create,
        Update,
        Delete,
    }

    /// <returns>False only for unknown resource kind.</returns>
    internal static bool TryGetJwtRequirement(string resourceKind, Operation operation, out string scopeKey, out string permissionKey)
    {
        scopeKey = "";
        permissionKey = "";
        switch (resourceKind)
        {
            case ResourceGrantKinds.Product:
                scopeKey = "products";
                permissionKey = operation switch
                {
                    Operation.List => "productPermissionsList",
                    Operation.Create => "productPermissionCreate",
                    Operation.Update => "productPermissionUpdate",
                    Operation.Delete => "productPermissionDelete",
                    _ => "",
                };
                break;
            case ResourceGrantKinds.Workflow:
                scopeKey = "workflows";
                permissionKey = operation switch
                {
                    Operation.List => "workflowPermissionsList",
                    Operation.Create => "workflowPermissionCreate",
                    Operation.Update => "workflowPermissionUpdate",
                    Operation.Delete => "workflowPermissionDelete",
                    _ => "",
                };
                break;
            case ResourceGrantKinds.Explorer:
                scopeKey = "explorer";
                permissionKey = operation switch
                {
                    Operation.List => "queryPermissionsList",
                    Operation.Create => "queryPermissionCreate",
                    Operation.Update => "queryPermissionUpdate",
                    Operation.Delete => "queryPermissionDelete",
                    _ => "",
                };
                break;
            case ResourceGrantKinds.Connection:
                scopeKey = "connections";
                permissionKey = operation switch
                {
                    Operation.List => "connectionPermissionsList",
                    Operation.Create => "connectionPermissionCreate",
                    Operation.Update => "connectionPermissionUpdate",
                    Operation.Delete => "connectionPermissionDelete",
                    _ => "",
                };
                break;
            case ResourceGrantKinds.Job:
                scopeKey = "jobs";
                permissionKey = operation switch
                {
                    Operation.List => "jobPermissionsList",
                    Operation.Create => "jobPermissionCreate",
                    Operation.Update => "jobPermissionUpdate",
                    Operation.Delete => "jobPermissionDelete",
                    _ => "",
                };
                break;
            case ResourceGrantKinds.Repository:
                scopeKey = "repositories";
                permissionKey = operation switch
                {
                    Operation.List => "repositoryPermissionsList",
                    Operation.Create => "repositoryPermissionCreate",
                    Operation.Update => "repositoryPermissionUpdate",
                    Operation.Delete => "repositoryPermissionDelete",
                    _ => "",
                };
                break;
            case ResourceGrantKinds.BiBoard:
                scopeKey = "bi";
                permissionKey = operation switch
                {
                    Operation.List => "biBoardPermissionsList",
                    Operation.Create => "biBoardPermissionCreate",
                    Operation.Update => "biBoardPermissionUpdate",
                    Operation.Delete => "biBoardPermissionDelete",
                    _ => "",
                };
                break;
            case ResourceGrantKinds.UserDelegate:
                scopeKey = "users";
                permissionKey = operation switch
                {
                    Operation.List => "userPermissionsList",
                    Operation.Create => "userPermissionCreate",
                    Operation.Update => "userPermissionUpdate",
                    Operation.Delete => "userPermissionDelete",
                    _ => "",
                };
                break;
            case ResourceGrantKinds.RoleDelegate:
                scopeKey = "roles";
                permissionKey = operation switch
                {
                    Operation.List => "rolePermissionsList",
                    Operation.Create => "rolePermissionCreate",
                    Operation.Update => "rolePermissionUpdate",
                    Operation.Delete => "rolePermissionDelete",
                    _ => "",
                };
                break;
            default:
                return false;
        }

        return permissionKey.Length > 0;
    }
}
