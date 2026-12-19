import { afterEach, describe, expect, it } from "vitest";
import { focus, unreadChannels, unreadGroups } from "@modules/collab/CollabFocus";
import type { Collab } from "@modules/collab/collab";

const ch = (id: string, kind: Collab.Channel["kind"], unread: number, mentions = 0): Collab.Channel => ({
    id,
    kind,
    name: id,
    private: false,
    member: true,
    unread,
    mentions,
    lastMessageAt: "2026-12-19T10:00:00Z",
});

const mine = (over: Partial<NonNullable<typeof focus.mine>>) => {
    focus.mine = {
        status: { userId: 2, dnd: false, meeting: false },
        dnd: false,
        calendarStatus: true,
        levels: {},
        stars: [],
        sections: [],
        ...over,
    } as NonNullable<typeof focus.mine>;
};

afterEach(() => {
    focus.mine = null;
});

describe("Unreads grouped by the person's sidebar sections", () => {
    it("puts starred first, then each section in the person's order, then the plain lists", () => {
        mine({
            stars: ["star"],
            sections: [
                { id: 7, name: "Release work", collapsed: true, channels: ["rel-a", "rel-b"] },
                { id: 9, name: "Customers", collapsed: false, channels: ["cust"] },
            ],
        });
        const groups = unreadGroups([
            ch("plain", "channel", 3),
            ch("dm", "dm", 1),
            ch("cust", "channel", 2),
            ch("rel-b", "channel", 1),
            ch("star", "channel", 4),
            ch("rel-a", "channel", 5),
            ch("meet", "meeting", 1),
        ]);
        expect(groups.map((g) => [g.key, g.name, g.items.map((c) => c.id)])).toEqual([
            ["starred", "Starred", ["star"]],
            ["section-7", "Release work", ["rel-b", "rel-a"]],
            ["section-9", "Customers", ["cust"]],
            ["channel", "Channels", ["plain"]],
            ["dm", "Direct messages", ["dm"]],
            ["meeting", "Meetings", ["meet"]],
        ]);
    });

    it("lists a starred channel once, under Starred, even when it is also in a section", () => {
        mine({ stars: ["both"], sections: [{ id: 1, name: "Release work", collapsed: false, channels: ["both"] }] });
        const groups = unreadGroups([ch("both", "channel", 2)]);
        expect(groups.map((g) => g.key)).toEqual(["starred"]);
    });

    it("shows a muted channel only when it holds a mention, inside its section", () => {
        mine({
            levels: { quiet: "muted", loud: "muted" },
            sections: [{ id: 3, name: "Release work", collapsed: true, channels: ["quiet", "loud"] }],
        });
        const groups = unreadGroups([ch("quiet", "channel", 6, 0), ch("loud", "channel", 2, 1)]);
        expect(groups).toHaveLength(1);
        expect(groups[0]!.name).toBe("Release work");
        expect(groups[0]!.items.map((c) => c.id)).toEqual(["loud"]);
    });

    it("on Mentions only, plain unread messages do not list the channel; a mention does", () => {
        mine({ levels: { a: "mentions", b: "mentions" } });
        expect(unreadChannels([ch("a", "channel", 4), ch("b", "channel", 1, 1)]).map((c) => c.id)).toEqual(["b"]);
    });

    it("leaves out empty sections and uses the sidebar's own labels for the plain lists", () => {
        mine({ sections: [{ id: 4, name: "Empty", collapsed: false, channels: ["read"] }] });
        const groups = unreadGroups([ch("read", "channel", 0), ch("x", "channel", 1), ch("y", "dm", 2)], {
            channels: "CH",
            dms: "DM",
            meetings: "MT",
        });
        expect(groups.map((g) => g.name)).toEqual(["CH", "DM"]);
    });

    it("without saved focus everything falls into the plain lists", () => {
        focus.mine = null;
        expect(unreadGroups([ch("x", "channel", 1), ch("y", "dm", 1)]).map((g) => g.key)).toEqual(["channel", "dm"]);
    });
});
