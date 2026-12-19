import m from "mithril";
import { afterEach, describe, expect, it, vi } from "vitest";
import { answerCheckLink } from "@core/answerCheckLink";
import { AnswerCheck, editKey, sameSql, staleChip } from "@modules/aichats/AnswerCheck";

// A2: "Which did you mean?" on a ranking with two readings. Picking the other reading reruns the answer through the hub
// (RerunAnswer, the server builds the SQL) and the rows appear under the answer; a rerun that fails tells the reader why
// and keeps the card so they can try again.
const ask = {
    check: { status: "none" },
    term: "rank:id,publisher_name",
    chips: [
        {
            id: "metric",
            kind: "metric",
            label: "Metric",
            value: "current",
            editable: true,
            options: [{ key: "count_rows", label: "Number of rows" }],
        },
    ],
    ask: {
        term: "rank:id,publisher_name",
        readings: [
            { key: "current", label: "Total of weight kg", leader: "", value: "99,000,083", sql: "", current: true },
            {
                key: "count_rows",
                label: "Number of rows",
                leader: "Marvel Comics",
                value: "387",
                sql: "",
                current: false,
            },
        ],
    },
};
const rerun = {
    rerun: {
        answerId: "b2",
        label: "Number of rows",
        columns: ["publisher_name", "Number of rows"],
        rows: [
            ["Marvel Comics", "387"],
            ["DC Comics", "224"],
        ],
    },
};

const flush = async () => {
    for (let i = 0; i < 5; i++) await new Promise((r) => setTimeout(r, 0));
    m.redraw.sync();
};

const mount = async (hub: (method: string, req: any) => Promise<any>) => {
    const invoke = vi.fn(hub);
    answerCheckLink.connection = { invoke };
    const root = document.createElement("div");
    root.className = "ConversationList";
    document.body.appendChild(root);
    m.mount(root, { view: () => m(AnswerCheck, { context: { checkId: "a1" } as VPTypeAIChats.AnswerContext }) });
    await flush();
    return { root, invoke };
};

afterEach(() => {
    document.body.innerHTML = "";
    answerCheckLink.connection = undefined;
});

describe("answer check: choosing a reading reruns the answer", () => {
    it("shows the rerun's rows (with its own checks) under the answer", async () => {
        const { root, invoke } = await mount(async (method, req) =>
            method == "RerunAnswer" ? rerun : req.answerId == "b2" ? { check: { status: "none" }, chips: [] } : ask,
        );
        expect(root.querySelectorAll("[data-reading]").length).toBe(2);
        (root.querySelector('[data-reading="other"]') as HTMLButtonElement).click();
        await flush();
        expect(invoke).toHaveBeenCalledWith("RerunAnswer", { answerId: "a1", readingKey: "count_rows" });
        const region = root.querySelector("[data-rerun]");
        expect(region).not.toBeNull();
        expect(region!.textContent).toContain("Rerun: Number of rows");
        expect([...region!.querySelectorAll("th")].map((t) => t.textContent)).toEqual([
            "publisher_name",
            "Number of rows",
        ]);
        expect(region!.querySelectorAll("tbody tr").length).toBe(2);
        // the rerun is checkable like the first answer: its own check section asked the hub for answer b2
        expect(region!.querySelector("[data-answer-check]")).not.toBeNull();
        expect(invoke).toHaveBeenCalledWith("CheckAnswer", expect.objectContaining({ answerId: "b2" }));
        expect(root.querySelector("[data-ask]")).toBeNull();
        expect(root.querySelector("[data-check-error]")).toBeNull();
    });

    it("tells the reader when the rerun fails and keeps the card to try again", async () => {
        let fail = true;
        const { root, invoke } = await mount(async (method, req) =>
            method == "RerunAnswer"
                ? fail
                    ? { error: "The query couldn't be checked, so it wasn't run." }
                    : rerun
                : req.answerId == "b2"
                  ? { check: { status: "none" }, chips: [] }
                  : ask,
        );
        (root.querySelector('[data-reading="other"]') as HTMLButtonElement).click();
        await flush();
        const alert = root.querySelector("[data-check-error]");
        expect(alert?.getAttribute("role")).toBe("alert");
        expect(alert?.textContent).toContain("The query couldn't be checked, so it wasn't run.");
        expect(root.querySelector("[data-rerun]")).toBeNull();
        expect(root.querySelector("[data-ask]")).not.toBeNull();

        // trying again works, and the error goes away
        fail = false;
        (root.querySelector('[data-reading="other"]') as HTMLButtonElement).click();
        await flush();
        expect(invoke.mock.calls.filter((c) => c[0] == "RerunAnswer").length).toBe(2);
        expect(root.querySelector("[data-rerun]")).not.toBeNull();
        expect(root.querySelector("[data-check-error]")).toBeNull();
        expect(root.querySelector("[data-ask]")).toBeNull();
    });

    it("tells the reader when the hub call itself fails", async () => {
        const { root } = await mount(async (method) => {
            if (method == "RerunAnswer") throw new Error("connection lost");
            return ask;
        });
        (root.querySelector('[data-reading="other"]') as HTMLButtonElement).click();
        await flush();
        expect(root.querySelector("[data-check-error]")?.textContent).toContain("That change can't be applied.");
        expect(root.querySelector("[data-ask]")).not.toBeNull();
    });

    it("shows a failed metric chip change too", async () => {
        const { root } = await mount(async (method) =>
            method == "RerunAnswer" ? { error: "That change can't be applied." } : ask,
        );
        (root.querySelector('[data-chip="metric"]') as HTMLButtonElement).click();
        await flush();
        (root.querySelector("[data-chip-editor] button") as HTMLButtonElement).click();
        await flush();
        expect(root.querySelector("[data-check-error]")?.textContent).toContain("That change can't be applied.");
    });
});

describe("answer check: a chip edit is found again however the next answer quotes the column", () => {
    const edits = {
        [editKey({ kind: "filter", column: "`s`.`height_cm`", label: "Filter" })]: {
            from: "`s`.`height_cm` > 150",
            operator: ">",
            value: "190",
        },
    };
    const chip = (column: string, value: string) => ({
        kind: "filter" as const,
        label: "Filter",
        column,
        numeric: true,
        editable: true,
        value,
    });

    it("matches s.height_cm > 150 to an edit made on `s`.`height_cm` > 150", () => {
        expect(staleChip([chip("s.height_cm", "s.height_cm > 150")], edits)?.column).toBe("s.height_cm");
        expect(staleChip([chip('"s"."height_cm"', '"s"."height_cm"  >  150')], edits)).toBeDefined();
    });

    it("leaves an answer that already has the edit, and keeps text values' case", () => {
        expect(staleChip([chip("s.height_cm", "s.height_cm > 190")], edits)).toBeUndefined();
        expect(sameSql("p.publisher_name = 'Marvel'")).not.toBe(sameSql("p.publisher_name = 'marvel'"));
    });
});
