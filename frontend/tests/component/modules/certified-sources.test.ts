import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { CertifiedSourcesSetting } from "@modules/access/CertifiedSourcesSetting";
import { ChunkContext } from "@modules/aichats/AnswerContext";
import { certifiedSources } from "@modules/aichats/ChatInput";

describe("Certified sources only", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        root = undefined;
        vi.restoreAllMocks();
    });

    test("admin setting: shows the saved default and saves a change with PUT", async () => {
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        const query = vi.spyOn($U.http, "query").mockImplementation(((o: any) => Promise.resolve({ mode: o.method == "PUT" ? o.body.mode : "off" })) as any);
        root = renderComponent(CertifiedSourcesSetting, {});
        await flushRedraw();
        m.render(root, m(CertifiedSourcesSetting, {}));
        const select = root.querySelector("select") as HTMLSelectElement;
        expect(select.value).toBe("off");
        expect([...select.options].map((o) => o.value)).toEqual(["off", "on", "choose"]);
        select.value = "choose";
        select.dispatchEvent(new Event("change"));
        await flushRedraw();
        expect(query).toHaveBeenCalledWith(expect.objectContaining({ url: "/system/certified-sources", method: "PUT", body: { mode: "choose" } }));
    });

    test("admin setting: people who can't administer roles never see it or ask for it", async () => {
        vi.spyOn($U.auth, "can").mockReturnValue(false);
        const query = vi.spyOn($U.http, "query").mockImplementation((() => Promise.resolve({ mode: "on" })) as any);
        root = renderComponent(CertifiedSourcesSetting, {});
        await flushRedraw();
        expect(query).not.toHaveBeenCalled();
        expect(root.querySelector("select")).toBeNull();
    });

    test("chat: an unreadable setting is asked for again, not hidden for good", async () => {
        vi.spyOn($U.http, "query").mockImplementation((() => Promise.reject(new Error("offline"))) as any);
        certifiedSources.loaded = false;
        await certifiedSources.load();
        expect(certifiedSources.loaded).toBe(false);
        vi.spyOn($U.http, "query").mockImplementation((() => Promise.resolve({ mode: "on" })) as any);
        await certifiedSources.load();
        expect(certifiedSources.mode).toBe("on");
        expect(certifiedSources.loaded).toBe(true);
        certifiedSources.mode = "off";
    });

    test("Reasoning: an answer lists the mode and the certified items it used", () => {
        root = renderComponent(ChunkContext, {
            chunk: { data: { question: "q", certified: { on: true, line: "Certified sources only: on", products: ["Flights"], glossaryTerms: ["On-time"], metrics: ["Cancelled flights"] } } } as any,
        });
        const text = root.textContent ?? "";
        expect(text).toContain("Certified sources only: on");
        expect(text).toContain("Flights");
        expect(text).toContain("On-time");
        expect(text).toContain("Cancelled flights");
    });

    test("Reasoning: a refusal shows the mode on, why, that nothing was used and the product not used", () => {
        root = renderComponent(ChunkContext, {
            chunk: { data: { question: "q", certified: { on: true, refused: true, reason: "Churn isn't a certified data product.", notUsed: ["Churn draft"] } } } as any,
        });
        const text = root.textContent ?? "";
        expect(text).toContain("Certified sources only");
        expect(text).toContain("Churn isn't a certified data product.");
        expect(text).toContain("Nothing was used.");
        expect(text).toContain("Churn draft (not certified, not used)");
        expect(root.querySelector("[data-key-figures]")).toBeNull();
    });
});
