import { describe, expect, it } from "vitest";
import { flatNav, helpPageFor, rankDocs, renderPage, resolveAsset, resolveLink, type HelpIndex } from "@modules/help/helpDocs";

const index: HelpIndex = {
    tabs: [
        { tab: "Guide", groups: [{ group: "Get started", pages: ["index"] }, { group: "PulseIQ", pages: ["pulseiq/index", "pulseiq/ask-a-question"] }] },
        { tab: "DevOps", groups: [{ group: "Overview", pages: ["devops/index"] }] },
    ],
    pages: {
        index: { title: "Home", description: "" },
        "pulseiq/index": { title: "PulseIQ", description: "Ask questions" },
        "pulseiq/ask-a-question": { title: "Ask a question in chat", description: "Type a question" },
        "admin/index": { title: "Administration", description: "" },
        "devops/index": { title: "DevOps", description: "" },
    },
};
const known = (id: string) => !!index.pages[id];

describe("help navigation", () => {
    it("flattens tabs › groups › pages in order", () => {
        expect(flatNav(index).map((x) => x.id)).toEqual(["index", "pulseiq/index", "pulseiq/ask-a-question", "devops/index"]);
        expect(flatNav(index)[2]).toMatchObject({ tab: "Guide", group: "PulseIQ" });
    });
});

describe("resolveLink", () => {
    it("resolves relative and root guide links to page ids", () => {
        expect(resolveLink("ask-a-question.md", "pulseiq/index", known)).toEqual({ kind: "page", id: "pulseiq/ask-a-question", hash: "" });
        expect(resolveLink("../admin/index.md#roles", "pulseiq/index", known)).toEqual({ kind: "page", id: "admin/index", hash: "roles" });
        expect(resolveLink("../admin/", "pulseiq/index", known)).toEqual({ kind: "page", id: "admin/index", hash: "" });
        expect(resolveLink("../index.md", "pulseiq/index", known)).toEqual({ kind: "page", id: "index", hash: "" });
        expect(resolveLink("pulseiq/index.md", "index", known)).toEqual({ kind: "page", id: "pulseiq/index", hash: "" });
        expect(resolveLink("/pulseiq/ask-a-question", "devops/index", known)).toEqual({ kind: "page", id: "pulseiq/ask-a-question", hash: "" });
        expect(resolveLink("/admin", "index", known)).toEqual({ kind: "page", id: "admin/index", hash: "" });
    });
    it("keeps anchors, external links and app routes apart", () => {
        expect(resolveLink("#before-you-start", "pulseiq/index", known)).toEqual({ kind: "anchor", hash: "before-you-start" });
        expect(resolveLink("https://diataxis.fr/", "index", known)).toEqual({ kind: "external", href: "https://diataxis.fr/" });
        expect(resolveLink("/bi", "index", known)).toEqual({ kind: "app", href: "/bi" });
    });
    it("resolves images against the page's folder or the guide root", () => {
        expect(resolveAsset("../images/pulseiq/home.png", "pulseiq/index")).toBe("/guide/images/pulseiq/home.png");
        expect(resolveAsset("/images/a.png", "pulseiq/index")).toBe("/guide/images/a.png");
        expect(resolveAsset("https://x.test/a.png", "index")).toBe("https://x.test/a.png");
    });
});

describe("renderPage", () => {
    const md = [
        "---",
        'title: "PulseIQ"',
        'description: "Ask \\"anything\\""',
        "---",
        "",
        '[//]: # "screenshot: / — home"',
        "Intro with [a question](ask-a-question.md), [admin](../admin/index.md#x), [web](https://example.com) and [up](#where-to-find-it).",
        "",
        "## Where to find it",
        "### Where to find it",
        "## What's on the page",
        "Run `scripts/<cloud>.sh` or <cloud> outside code, <script>alert(1)</script>",
        "",
        "![Home](../images/pulseiq/home.png)",
    ].join("\n");
    const page = renderPage(md, "pulseiq/index", known);

    it("reads the front matter and drops comments", () => {
        expect(page.title).toBe("PulseIQ");
        expect(page.description).toBe('Ask "anything"');
        expect(page.html).not.toContain("screenshot");
    });
    it("rewrites links: guide pages into /help, external into a new tab, anchors in place", () => {
        expect(page.html).toContain('href="/help/pulseiq/ask-a-question" data-help-page');
        expect(page.html).toContain('href="/help/admin/index#x" data-help-page');
        expect(page.html).toContain('href="https://example.com" target="_blank" rel="noopener noreferrer"');
        expect(page.html).toContain('href="#where-to-find-it" data-help-anchor');
        expect(page.html).toContain('src="/guide/images/pulseiq/home.png"');
    });
    it("anchors h2/h3 with unique ids for On this page", () => {
        expect(page.headings).toEqual([
            { id: "where-to-find-it", text: "Where to find it", level: 2 },
            { id: "where-to-find-it-1", text: "Where to find it", level: 3 },
            { id: "whats-on-the-page", text: "What's on the page", level: 2 },
        ]);
    });
    it("shows raw HTML as text, never runs it", () => {
        expect(page.html).not.toContain("<script>");
        expect(page.html).toContain("&lt;cloud&gt;");
    });
});

describe("contextual help and search", () => {
    it("maps app routes to guide pages", () => {
        expect(helpPageFor("/")).toBe("pulseiq/index");
        expect(helpPageFor("/workiq")).toBe("workiq/index");
        expect(helpPageFor("/workiq/file/12")).toBe("workiq/index");
        expect(helpPageFor("/collab/mail")).toBe("collabiq/read-and-organize-mail");
        expect(helpPageFor("/collab")).toBe("collabiq/index");
        expect(helpPageFor("/bi")).toBe("pulsebi/index");
        expect(helpPageFor("/products?tab=x")).toBe("data-products/index");
        expect(helpPageFor("/explorer")).toBe("data-products/query-data-in-explorer");
        expect(helpPageFor("/decisioniq/5/7")).toBe("decisioniq/index");
        expect(helpPageFor("/access/roles/3")).toBe("admin/create-a-role");
        expect(helpPageFor("/access")).toBe("admin/index");
        expect(helpPageFor("/aimodels")).toBe("admin/configure-ai-models");
        expect(helpPageFor("/help/pulseiq/ask-a-question")).toBe("pulseiq/ask-a-question");
        expect(helpPageFor("/somewhere-else")).toBe("index");
    });
    it("ranks title matches first and needs every word", () => {
        const rows = [
            { id: "pulseiq/index", title: "PulseIQ", description: "Ask questions", headings: "", text: "chat about data" },
            { id: "pulseiq/ask-a-question", title: "Ask a question in chat", description: "", headings: "", text: "type a question" },
        ];
        expect(rankDocs(rows, index, "ask question").map((h) => h.id)).toEqual(["pulseiq/ask-a-question", "pulseiq/index"]);
        expect(rankDocs(rows, index, "chat")[0]).toMatchObject({ id: "pulseiq/ask-a-question", group: "PulseIQ" });
        expect(rankDocs(rows, index, "chat zebra")).toEqual([]);
    });
});
