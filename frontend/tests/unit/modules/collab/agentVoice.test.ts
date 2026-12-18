import { describe, expect, it } from "vitest";
import { spokenText } from "../../../../src/modules/collab/agentVoice";

describe("spokenText", () => {
    it("drops emoji so a voice does not read them by name", () => {
        expect(spokenText("Recently I posted: 🤖 After recording")).toBe("Recently I posted: After recording");
        expect(spokenText("Done ✅ and shipped 🚀!")).toBe("Done and shipped!");
        expect(spokenText("Team 👨‍💻🏽 ready ❤️")).toBe("Team ready");
    });
    it("drops markdown marks and keeps ordinary text", () => {
        expect(spokenText("This is **really** `important`")).toBe("This is really important");
        expect(spokenText("Café naïve 50% – ok, A1 and 2 items")).toBe("Café naïve 50% – ok, A1 and 2 items");
    });
});
