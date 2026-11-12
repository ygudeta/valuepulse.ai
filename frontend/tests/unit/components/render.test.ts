import { describe, test, expect, afterEach, beforeEach } from "vitest";
import { $V } from "@core/values";
import { cleanupComponent, renderComponent } from "../../helpers/render";
import { PagePlaceholder } from "@elements/PagePlaceholder";
import { AppLogo } from "@elements/AppLogo";
import { NoData } from "@elements/NoData";
import { AuthPage } from "@modules/auth/AuthPage";
import { EfficiencyPage } from "@modules/efficiency/EfficiencyPage";
import { GovernancePage } from "@modules/governance/GovernancePage";

describe("Element rendering", () => {
    let root: HTMLElement;

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("PagePlaceholder renders title and description", () => {
        root = renderComponent(PagePlaceholder, {
            theme: "warning",
            title: "Coming soon",
            description: "Work in progress",
            icon: "vp:i-[mdi--alert]",
        });

        expect(root.querySelector(".PagePlaceholder")).toBeTruthy();
        expect(root.querySelector("h2")?.textContent).toBe("Coming soon");
        expect(root.querySelector("p")?.textContent).toBe("Work in progress");
    });

    test("AppLogo renders svg with requested size", () => {
        root = renderComponent(AppLogo, { size: 2 });
        const svg = root.querySelector("svg.AppLogo");
        expect(svg).toBeTruthy();
        expect(svg?.getAttribute("width")).toBe(String(32));
    });

    test("NoData renders mini placeholder text", () => {
        root = renderComponent(NoData, {
            mini: true,
            description: "Nothing here",
        });

        expect(root.querySelector(".NoData")?.getAttribute("data-nodata-mini")).toBe("");
        expect(root.querySelector(".NoData small")?.textContent).toBe("Nothing here");
    });
});

describe("Module page rendering", () => {
    let root: HTMLElement;

    beforeEach(() => {
        $V.user.logged = true;
        $V.user.me = { name: "Test User" } as VPTypeUsers.UserFull;
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
    });

    test("AuthPage renders brand and provider buttons", () => {
        root = renderComponent(AuthPage);
        expect(root.querySelector(".AuthPage")).toBeTruthy();
        expect(root.querySelector("[data-brand]")).toBeTruthy();
        expect(root.querySelectorAll("[data-providers] button").length).toBeGreaterThanOrEqual(2);
    });

    test("EfficiencyPage renders placeholder inside page wrapper", () => {
        root = renderComponent(EfficiencyPage);
        expect(root.querySelector(".PageWrapper.EfficiencyPage")).toBeTruthy();
        expect(root.querySelector(".PagePlaceholder")).toBeTruthy();
    });

    test("GovernancePage renders placeholder shell without permission", () => {
        // prototype mode grants every permission; outside it, a user with no role sees the placeholder
        $V.api.current = "staging";
        root = renderComponent(GovernancePage);
        expect(root.querySelector(".PageWrapper.GovernancePage")).toBeTruthy();
        expect(root.querySelector(".PagePlaceholder")).toBeTruthy();
    });
});
