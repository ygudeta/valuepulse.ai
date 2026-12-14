import { describe, expect, it } from "vitest";
import { describeEvent, label, linkHref, type Event } from "./model";

const event = (over: Partial<Event>): Event => ({ id: "1", at: "", itemId: "5", actor: { id: "20", name: "Atlas (AI agent)", kind: "agent" }, credential: "agent-credential", type: "field", ...over });

describe("work tracker words and links", () => {
    it("says statuses, kinds and credentials in plain words", () => {
        expect(label("InReview")).toBe("In review");
        expect(label("agent-credential")).toBe("agent credential");
        expect(describeEvent(event({ type: "status", oldValue: "Backlog", newValue: "InProgress" }))).toBe("moved it from Backlog to In progress");
        expect(describeEvent(event({ type: "link.added", field: "PullRequest", newValue: "PR 1" }))).toBe("added a Pull request link: PR 1");
        expect(describeEvent(event({ type: "denied", field: "item.update" }))).toContain("refused");
    });

    it("links into CollabIQ and WorkIQ, and nowhere when the target isn't shared with you", () => {
        expect(linkHref({ id: "1", kind: "CollabThread", title: "", targetId: "abc" })).toBe("/collab/chat?c=abc");
        expect(linkHref({ id: "2", kind: "WorkDocument", title: "", targetId: null })).toBe("");
        expect(linkHref({ id: "3", kind: "Commit", title: "", url: "https://example.test/c" })).toBe("https://example.test/c");
    });
});
