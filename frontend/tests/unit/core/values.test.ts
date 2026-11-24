import { describe, test, expect } from "vitest";
import { $V } from "@core/values";

describe("$V core configuration", () => {
    test("uses vp as application slang", () => {
        expect($V.appSlang).toBe("vp");
    });

    test("defines collection pagination defaults", () => {
        expect($V.sizes.collection.limit).toBeGreaterThan(0);
        expect($V.sizes.collection.skip).toBe(0);
    });

    test("exposes query parameter keys", () => {
        expect($V.parameters.queries.limit).toBe("limit");
        expect($V.parameters.queries.skip).toBe("skip");
    });
});

describe("$V routes", () => {
    test("lists all primary client routes", () => {
        const routes = $V.routes.list;
        expect(routes.home).toBe("/");
        expect(routes.auth).toBe("/auth");
        expect(routes.products).toBe("/products");
        expect(routes.users).toBe("/users");
        expect(routes.explorer).toBe("/explorer");
    });

    test("includes back-office routes", () => {
        expect($V.routes.list.boCompanies).toBe("/bo/companies");
        expect($V.routes.list.boAdmins).toBe("/bo/admins");
    });

    test("starts with empty resolved state container", () => {
        expect($V.routes.resolved.args).toEqual({});
        expect($V.routes.resolved.state).toBeNull();
    });
});

describe("$V API endpoints", () => {
    test("runs the suite against the prototype environment (offline fixtures)", () => {
        expect($V.api.current).toBe("prototype");
        expect($V.api.isProto).toBe(true);
    });

    test("resolves prototype user endpoints", () => {
        expect($V.api.endpoints.users.me).toContain("/proto/data/users");
        expect($V.api.endpoints.users.collection).toContain("/proto/data/users");
    });

    test("defines hub chat configuration", () => {
        expect($V.api.hub.endpoints.chat).toBeTruthy();
        expect($V.api.hub.methods.chat).toBeTruthy();
        expect($V.api.hub.events.initialChat).toBeTruthy();
    });

    test("provides staging and production roots", () => {
        expect($V.api.staging.root).toMatch(/^https:\/\//);
        expect($V.api.production.root).toMatch(/^https:\/\//);
    });
});

describe("$V storage defaults", () => {
    test("initializes theme preferences", () => {
        expect($V.storage.theme_system).toBe(true);
        expect($V.storage.theme_dark).toBe(false);
    });

    test("starts without auth tokens", () => {
        expect($V.storage.token_access).toBeUndefined();
        expect($V.storage.token_refresh).toBeUndefined();
    });
});

describe("$V user session", () => {
    test("starts logged out", () => {
        expect($V.user.logged).toBe(false);
        expect($V.user.loggingOut).toBe(false);
    });
});

describe("$V formats", () => {
    test("defines date format presets", () => {
        expect($V.formats.date.long).toHaveProperty("year", "numeric");
        expect($V.formats.date.short).toHaveProperty("month", "short");
    });
});

describe("$V base64 image signatures", () => {
    test("maps common image prefixes", () => {
        expect($V.base64.images.iVBORw0KGgo).toBe("png");
        expect($V.base64.images["/9j/"]).toBe("jpeg");
    });
});
