import { describe, expect, test } from "vitest";
import { describeEvent, linkHref, type Event } from "@modules/work/model";

describe("work tracker words and links", () => {
    test("names the kind of link that was added", () => {
        const event: Event = { id: "1", at: "", itemId: "5", actor: { id: "20", name: "Atlas (AI agent)", kind: "agent" }, credential: "agent-credential", type: "link.added", field: "PullRequest", newValue: "PR 1" };
        expect(describeEvent(event)).toBe("added a Pull request link: PR 1");
    });

    test("says 'an' before a kind that starts with a vowel", () => {
        const event: Event = { id: "1", at: "", itemId: "5", actor: { id: "20", name: "Atlas (AI agent)", kind: "agent" }, credential: "agent-credential", type: "link.removed", field: "Evidence" };
        expect(describeEvent(event)).toBe("removed an Evidence video link");
    });

    test("opens a WorkIQ document on the app's document route", () => {
        expect(linkHref({ id: "2", kind: "WorkDocument", title: "Plan", targetId: "abc" })).toBe("/workiq/file/abc");
    });

    test("sends a commit link to its own address", () => {
        expect(linkHref({ id: "3", kind: "Commit", title: "", url: "https://example.test/c" })).toBe("https://example.test/c");
    });
});
