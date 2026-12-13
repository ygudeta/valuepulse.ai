import { describe, expect, it } from "vitest";
import { mediaNotices } from "@modules/workiq/WorkIqMedia";

const setup = () => {
    const list = new Map<string, any>();
    let n = 0;
    const notices = mediaNotices(list, (t) => list.set((t.key = String(++n)), t));
    const messages = () => [...list.values()].map((t) => t.message);
    return { list, notices, messages };
};

describe("notices while a video or audio file is inserted", () => {
    it("takes the progress notice down when the work ends, and keeps what it found", () => {
        const { notices, messages } = setup();
        notices.say({ message: "Adding" }, true);
        notices.done();
        notices.say({ message: "No still picture" });
        expect(messages()).toEqual(["No still picture"]);
    });

    it("takes an earlier error down at the next attempt, and leaves other notices alone", () => {
        const { list, notices, messages } = setup();
        list.set("other", { message: "Saved elsewhere" });
        notices.say({ message: "Can't play this type" });
        notices.clear();
        expect(messages()).toEqual(["Saved elsewhere"]);
    });
});
