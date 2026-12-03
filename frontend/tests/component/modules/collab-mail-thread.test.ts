import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { collabApi } from "@modules/collab/collab";
import { CollabMail } from "@modules/collab/CollabMail";

const me = { name: "Ann Lee", email: "ann.lee@collab.local" };
const subject = "Alert: Weather cancellations spike · 1,289 (> 100)";
const at = (i: number) => new Date(Date.UTC(2026, 10, 27, 15, i)).toISOString();
// a long thread of read alerts with the same subject: Gmail-style folding kicks in at 3+
const thread = Array.from({ length: 6 }, (_, i) => ({
    uid: 100 + i,
    folder: "INBOX",
    from: me,
    to: [me],
    cc: [],
    replyTo: [],
    subject,
    date: at(i),
    attachments: [],
    messageId: `m${i}@collab.local`,
    html: `<p>Run ${i + 1}: 1,289 rows.</p>`,
}));

describe("Mail: opening a long thread", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    test("a thread with folded older messages draws instead of spinning", async () => {
        vi.spyOn(collabApi, "mailbox").mockResolvedValue({ address: me.email, name: me.name, domain: "collab.local", canCreate: true });
        vi.spyOn(collabApi, "folders").mockResolvedValue({
            address: me.email,
            folders: [{ name: "INBOX", label: "Inbox", role: "inbox", unread: 0, total: 6 }],
        } as any);
        vi.spyOn(collabApi, "messages").mockResolvedValue({
            folder: "INBOX",
            total: 1,
            page: 0,
            pageSize: 50,
            items: [
                {
                    uid: 105,
                    from: me,
                    to: [me],
                    subject,
                    date: at(5),
                    preview: "Run 6",
                    seen: true,
                    flagged: false,
                    attachments: 0,
                    messageId: "m5@collab.local",
                    thread: subject.toLowerCase(),
                    invite: false,
                },
            ],
        } as any);
        vi.spyOn(collabApi, "conversation").mockResolvedValue({ subject, items: thread } as any);
        vi.spyOn(collabApi, "people").mockResolvedValue([] as any);
        vi.spyOn(collabApi, "snoozes").mockResolvedValue([] as any);
        vi.spyOn(collabApi as any, "replyIdeas").mockResolvedValue({ replies: [] });

        root = renderComponent(CollabMail as any, {});
        await flushRedraw();
        await new Promise((r) => setTimeout(r, 20));
        m.render(root, m(CollabMail as any, {}));
        (root.querySelector("[data-mail-row]") as HTMLElement).click();
        await new Promise((r) => setTimeout(r, 20));
        expect(() => m.render(root!, m(CollabMail as any, {}))).not.toThrow();

        expect(root.querySelector("[data-mail-read]")).not.toBeNull();
        expect(root.querySelector("[data-older]")?.textContent).toMatch(/\d/); // the folded "N older messages" line
        expect(root.querySelector("[data-collab-empty] [data-spinner]")).toBeNull();
    });
});
