import { describe, test, expect, beforeEach } from "vitest";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

describe("$U.storage", () => {
    beforeEach(() => {
        localStorage.clear();
    });

    test("get reads persisted storage blob", () => {
        localStorage.setItem(
            $V.appSlang,
            JSON.stringify({ theme_dark: true, theme_system: false, token_access: "abc", token_refresh: undefined }),
        );
        expect($U.storage.get("theme_dark")).toBe(true);
        expect($U.storage.get("token_access")).toBe("abc");
    });

    test("set writes single key into persisted blob", () => {
        $U.storage.set("theme_dark", true);
        const raw = localStorage.getItem($V.appSlang);
        expect(raw).toBeTruthy();
        expect(JSON.parse(raw!)).toMatchObject({ theme_dark: true });
    });
});

describe("$U.theme", () => {
    beforeEach(() => {
        localStorage.clear();
        document.documentElement.dataset.theme = "light";
    });

    test("set dark mode updates DOM dataset and storage", () => {
        $U.theme.set("dark");
        expect(document.documentElement.dataset.theme).toBe("dark");
        expect($V.storage.theme_dark).toBe(true);
        expect($V.storage.theme_system).toBe(false);
    });

    test("set light mode updates DOM dataset and storage", () => {
        $U.theme.set("light");
        expect(document.documentElement.dataset.theme).toBe("light");
        expect($V.storage.theme_dark).toBe(false);
    });

    test("swap toggles between light and dark", () => {
        $U.theme.set("dark");
        $U.theme.swap();
        expect($V.storage.theme_dark).toBe(false);
        $U.theme.swap();
        expect($V.storage.theme_dark).toBe(true);
    });
});

describe("$U.toast", () => {
    test("open registers toast in global list", () => {
        $U.toast.open({ type: "info", message: "Hello" });
        expect($V.toasts.list.size).toBe(1);
        const toast = Array.from($V.toasts.list.values())[0];
        expect(toast.message).toBe("Hello");
    });

    test("open with only clears previous toasts", () => {
        $U.toast.open({ message: "First" });
        $U.toast.open({ message: "Second", only: true });
        expect($V.toasts.list.size).toBe(1);
        expect(Array.from($V.toasts.list.values())[0].message).toBe("Second");
    });
});
