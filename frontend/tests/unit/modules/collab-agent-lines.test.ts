import { describe, expect, it } from "vitest";
import { linesToSpeak } from "@modules/collab/agentVoice";
import { initials } from "@modules/collab/collab";

const start = Date.parse("2026-12-13T09:00:00Z");
const msg = (userId: number, offsetSeconds: number) => ({ userId, createdAt: new Date(start + offsetSeconds * 1000).toISOString() });

describe("which agent messages are read out", () => {
    it("reads each agent's status to someone who opens the room after it was posted", () => {
        const fresh = [msg(11, -110), msg(12, -100), msg(11, 30)];
        // opened 5 minutes into the meeting: the statuses, not the older answer
        expect(linesToSpeak(fresh, true, start, start + 300000)).toEqual([fresh[0], fresh[1]]);
    });

    it("also reads what was said since the page was opened, and everything after the first read", () => {
        const fresh = [msg(11, -110), msg(11, 30)];
        expect(linesToSpeak(fresh, true, start, start)).toEqual(fresh);
        expect(linesToSpeak(fresh, false, start, start + 300000)).toEqual(fresh);
    });

    it("leaves messages from before the meeting unread", () => {
        expect(linesToSpeak([msg(11, -86400)], true, start, start)).toEqual([]);
    });
});

describe("avatar initials", () => {
    it("skips the AI agent suffix and separators", () => {
        expect(initials("Atlas · Factory Manager (AI agent)")).toBe("AF");
        expect(initials("Relay (AI agent)")).toBe("R");
        expect(initials("Ana Analyst")).toBe("AA");
    });
});
