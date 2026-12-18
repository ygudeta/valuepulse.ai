import { describe, expect, it } from "vitest";
import { nameControls } from "../../../src/modules/workiq/drawingScene";

const page = (html: string) => {
    const div = document.createElement("div");
    div.innerHTML = html;
    return div;
};

describe("editor button names (accessibility)", () => {
    it("names the menu button that has no text", () => {
        const div = page('<button class="main-menu-trigger"><svg></svg></button>');
        nameControls(div);
        expect(div.querySelector("button")!.getAttribute("aria-label")).toBe("Canvas menu");
    });

    it("keeps a name the editor already gave", () => {
        const div = page('<button class="main-menu-trigger" aria-label="Menu"></button>');
        nameControls(div);
        expect(div.querySelector("button")!.getAttribute("aria-label")).toBe("Menu");
    });

    it("puts the visible zoom percentage in the zoom button name and follows changes", () => {
        const div = page('<button class="reset-zoom-button" aria-label="Reset zoom">100%</button>');
        nameControls(div);
        const b = div.querySelector("button")!;
        expect(b.getAttribute("aria-label")).toBe("Reset zoom 100%");
        b.textContent = "150%";
        nameControls(div);
        expect(b.getAttribute("aria-label")).toBe("Reset zoom 150%");
    });
});
