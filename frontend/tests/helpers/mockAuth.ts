import { $V } from "@core/values";
import { loadProtoFile } from "../fixtures/protoLoader";

/** Simulate an authenticated session using proto user/role fixtures. */
export function mockLoggedInUser(overrides: Partial<VPTypeUsers.UserFull> = {}) {
    const user = (loadProtoFile("users.document.json") || {}) as VPTypeUsers.UserFull;
    const role = (loadProtoFile("roles.document.json") || { id: "role-1", name: "Test Role" }) as VPTypeRoles.RoleFull;

    $V.user.logged = true;
    $V.user.loggingOut = false;
    $V.user.me = { ...user, isBO: true, ...overrides };
    $V.user.role = role;
}

/** Simulate logged-out state (auth page, etc.). */
export function mockLoggedOutUser() {
    $V.user.logged = false;
    $V.user.loggingOut = false;
    $V.user.me = {} as VPTypeUsers.UserFull;
    $V.user.role = undefined;
}

/** Apply route context before rendering a page component. */
export function mockRouteContext(route: (typeof $V.routes.list)[keyof typeof $V.routes.list] | string, args: Record<string, unknown> = {}) {
    $V.routes.resolved.route = route as (typeof $V.routes.list)[keyof typeof $V.routes.list];
    $V.routes.resolved.path = route;
    $V.routes.resolved.args = args;
}
