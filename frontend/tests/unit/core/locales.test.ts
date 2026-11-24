import { describe, test, expect } from "vitest";
import { $L } from "@core/locales";

describe("$L locales", () => {
    test("defines brand labels", () => {
        expect($L.l001).toBe("ValuePulse");
        expect($L.l002).toBe("valuepulse.ai");
    });

    test("defines navigation module labels", () => {
        expect($L.l006).toBe("Products");
        expect($L.l010).toBe("Explorer");
        expect($L.l016).toBe("Jobs");
        expect($L.l037).toBe("Users");
    });

    test("keeps logo tokens as array", () => {
        expect(Array.isArray($L.l000)).toBe(true);
        expect($L.l000.join("")).toContain("value");
    });
});
