import { describe, test, expect, beforeEach } from "vitest";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";

const hex = (rgb: string) => $U.color.rgbRawToHex(rgb).toLowerCase();

describe("chart palettes", () => {
    beforeEach(() => (document.documentElement.dataset.theme = "light"));

    test("an entity keeps its colour on every chart of the board", () => {
        const store: VPTypeApp.ColorStore = { stop: 0 };
        store.used = [];
        const atl = $U.color.getRGB(store, true, "ATL");
        $U.color.getRGB(store, true, "BOS");
        store.used = []; // next chart, series in another order
        $U.color.getRGB(store, true, "BOS");
        expect($U.color.getRGB(store, true, "ATL")).toBe(atl);
    });

    test("two series of one chart never share a colour", () => {
        const store: VPTypeApp.ColorStore = { stop: 0, palette: "colorblind" };
        // eight entities seen on earlier charts: key 7 maps back onto slot 1
        for (let i = 0; i < 8; i++) ((store.used = []), $U.color.getRGB(store, true, `e${i}`));
        store.used = [];
        const a = $U.color.getRGB(store, true, "e1"),
            b = $U.color.getRGB(store, true, "e7");
        expect(a).not.toBe(b);
    });

    test("Other is grey, never a palette colour", () => {
        const store: VPTypeApp.ColorStore = { stop: 0 };
        expect(hex($U.color.getRGB(store, true, "Other"))).toBe($A.colors.other.light.toLowerCase());
    });

    test("palette and mode pick the steps", () => {
        const store: VPTypeApp.ColorStore = { stop: 0, palette: "classic" };
        expect(hex($U.color.getRGB(store, true, "x"))).toBe($A.colors.palettes.classic.light[0].toLowerCase());
        document.documentElement.dataset.theme = "dark";
        const dark: VPTypeApp.ColorStore = { stop: 0, palette: "classic" };
        expect(hex($U.color.getRGB(dark, true, "x"))).toBe($A.colors.palettes.classic.dark[0].toLowerCase());
    });

    test("every palette has the same number of steps in both modes", () => {
        for (const p of Object.values($A.colors.palettes)) expect(p.dark.length).toBe(p.light.length);
    });
});
