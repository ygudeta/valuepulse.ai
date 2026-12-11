import { $V } from "@core/values";

/** Reset mutable global app state between tests. */
export function resetAppState() {
    // the suite runs offline against the proto JSON fixtures (the app itself defaults to staging)
    $V.api.current = "prototype";
    $V.storage = {
        theme_dark: false,
        theme_system: true,
        token_access: undefined,
        token_refresh: undefined,
    };
    $V.user = {
        loggingOut: false,
        logged: false,
        me: {} as VPTypeUsers.UserFull,
        role: undefined,
    };
    $V.fetching = false;
    $V.routes.resolved = {
        route: "/",
        path: "/",
        args: {},
        state: null,
        explorer: false,
    };
    $V.dialogs.list.clear();
    $V.toasts.list.clear();
    $V.floatings.list.clear();
    $V.charts.clear();
}
