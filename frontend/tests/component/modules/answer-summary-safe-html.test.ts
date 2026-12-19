import { afterEach, describe, expect, it } from "vitest";
import m from "mithril";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";
import { chunksToHtml } from "@modules/workiq/WorkIqAssistant";
import { safeHtml, literalMarkup, modelHtml, modelMarkdown } from "@core/html";
import { slidesOf } from "@modules/aichats/ResearchSlides";
import { answerHtmlOf } from "@modules/workiq/WorkIqAsk";
import { browserLikeSanitizerDom } from "../../helpers/sanitizerDom";

// browsers parse and walk HTML as the sanitizer expects; give happy-dom the same two behaviours
browserLikeSanitizerDom();

const IMG = "<img src=x onerror=window.__xss=1>";
const SCRIPT = "<script>window.__xss=2</script>";
const BOLD = "<b>bold</b>";

const draw = (chunks: Array<any>) => {
    const root = document.createElement("div");
    document.body.appendChild(root);
    m.render(root, m(ResponseChunks, { chunks }));
    return root;
};

/** no element anywhere carries an inline event handler */
const handlers = (root: Element) =>
    [...root.querySelectorAll("*")].flatMap((el) =>
        [...el.attributes].filter((a) => /^on/i.test(a.name)).map((a) => a.name),
    );

afterEach(() => {
    document.body.innerHTML = "";
    delete (window as any).__xss;
});

describe("model-written answer text is sanitised before it is rendered", () => {
    it("a markdown summary that repeats warehouse markup renders no img or script and runs nothing", () => {
        const root = draw([
            { type: "markdown", data: `The value ${IMG} starts with a tag. ${SCRIPT}\n\n**Revenue** rose.` },
            { type: "table", data: { columns: ["region", BOLD], rows: [[IMG, "1,234.50"]], limit: 1 } },
        ]);
        expect(root.querySelector("img")).toBeNull();
        expect(root.querySelector("script")).toBeNull();
        expect(handlers(root)).toEqual([]);
        expect((window as any).__xss).toBeUndefined();
        // formatting the summary meant to have survives
        expect(root.querySelector("[data-chunk-markdown] strong")?.textContent).toBe("Revenue");
        // table cells and headers stay literal text
        expect(root.querySelector("td")!.textContent).toBe(IMG);
        expect(root.querySelector("th:nth-child(2)")!.textContent).toBe(BOLD);
    });

    it("an html summary chunk drops script, iframe, handlers and javascript: links but keeps lists, links and emphasis", () => {
        const root = draw([
            {
                type: "html",
                data:
                    `<p>Top route: <strong>SFO</strong> ${IMG}</p>${SCRIPT}<iframe src="https://example.org"></iframe>` +
                    `<ul><li><em>one</em></li><li onclick="window.__xss=3">two</li></ul>` +
                    `<p><a href="https://example.org/report">report</a> <a href="javascript:window.__xss=4">bad</a> <a href="/products/7">product</a></p>`,
            },
        ]);
        const box = root.querySelector("[data-chunk-html]")!;
        expect(box.querySelector("img, script, iframe")).toBeNull();
        expect(handlers(root)).toEqual([]);
        expect(box.querySelector("strong")?.textContent).toBe("SFO");
        expect([...box.querySelectorAll("li")].map((li) => li.textContent)).toEqual(["one", "two"]);
        expect(box.querySelector("em")?.textContent).toBe("one");
        const links = [...box.querySelectorAll("a")];
        expect(links.map((a) => a.getAttribute("href"))).toEqual(["https://example.org/report", null, "/products/7"]);
        links.filter((a) => a.hasAttribute("href")).forEach((a) => expect(a.getAttribute("rel")).toContain("noopener"));
        expect((window as any).__xss).toBeUndefined();
    });

    it("list items, cards and navigation links from the model are sanitised too", () => {
        const root = draw([
            {
                type: "list",
                style: "disc",
                data: [
                    { html: `Value ${IMG}` },
                    { html: "Open it", action: { type: "navigate", value: "javascript:window.__xss=5" } },
                ],
            },
            { type: "cards", data: [{ html: `<b>Next</b><p>Drill ${IMG}</p>` }] },
        ]);
        expect(root.querySelector("img")).toBeNull();
        expect(handlers(root)).toEqual([]);
        expect(root.querySelector("a[data-chunk-list-navigate]")?.getAttribute("href")).toBeNull();
        expect(root.textContent).toContain("Open it");
        expect(root.querySelector("[data-chunk-cards] b, button b")?.textContent).toBe("Next");
    });
});

describe("safeHtml", () => {
    it("keeps answer formatting: headings, tables, code, figures and citation favicons", () => {
        const html =
            '<h3>Delays</h3><table><thead><tr><th colspan="2">Hub</th></tr></thead><tbody><tr><td>SFO</td><td><strong data-figure>1,234</strong></td></tr></tbody></table>' +
            '<pre><code>select 1</code></pre><span data-code class="vp:font-mono">SFO</span>' +
            '<a data-cite href="https://example.org" target="_blank"><img src="https://example.org/favicon.ico" alt=""></a>';
        const out = document.createElement("div");
        out.innerHTML = safeHtml(html);
        expect(out.querySelector("h3")?.textContent).toBe("Delays");
        expect(out.querySelector("th")?.getAttribute("colspan")).toBe("2");
        expect(out.querySelector("strong[data-figure]")?.textContent).toBe("1,234");
        expect(out.querySelector("pre code")?.textContent).toBe("select 1");
        expect(out.querySelector("span[data-code]")?.className).toBe("vp:font-mono");
        expect(out.querySelector("a[data-cite]")?.getAttribute("target")).toBe("_blank");
        expect(out.querySelector("a[data-cite] img")?.getAttribute("src")).toBe("https://example.org/favicon.ico");
    });

    it("drops pictures without an http(s) address, data: links, styles that load URLs and forms", () => {
        const out = document.createElement("div");
        out.innerHTML = safeHtml(
            `${IMG}<img src="data:image/svg+xml,<svg onload=alert(1)>"><a href="data:text/html,hi">d</a>` +
                `<p style="background:url(https://example.org/x)">s</p><p style="opacity:0.5">ok</p><form><input></form><svg><script>1</script></svg>`,
        );
        expect(out.querySelector("img, form, input, svg, script")).toBeNull();
        expect(out.querySelector("a")?.getAttribute("href")).toBeNull();
        expect(out.querySelectorAll("p")[0].getAttribute("style")).toBeNull();
        expect(out.querySelectorAll("p")[1].getAttribute("style")).toBe("opacity:0.5");
    });

    it("keeps plain text, including < and &, exactly once", () => {
        const out = document.createElement("div");
        out.innerHTML = safeHtml("<p>x &lt; y &amp; z</p>");
        expect(out.textContent).toBe("x < y & z");
    });
});

describe("answers saved to a Work document keep table text literal", () => {
    it("a markup cell is written as text, not stripped or run", () => {
        const r = chunksToHtml({ chunks: [{ type: "table", data: { columns: ["region", BOLD], rows: [[IMG, 3]] } }] });
        expect(r.tables[0].rows[0][0]).toBe(IMG);
        expect(r.tables[0].columns[1]).toBe(BOLD);
        const out = document.createElement("template");
        out.innerHTML = r.html;
        expect(out.content.querySelector("td")?.textContent).toBe(IMG);
        expect(out.content.querySelector("th:nth-child(2)")?.textContent).toBe(BOLD);
        expect(out.content.querySelector("td img, th b")).toBeNull();
    });
});

/*
 * Markup the model writes as text. The model quotes warehouse values in its prose ("The value '<img …>' starts with…",
 * "regions starting with \"<img\""). That markup is shown as typed, with the rest of the sentence intact; formatting the
 * answers use on purpose (<b>, <strong>, <em>, lists, links, tables, code) still renders, because answer text has always
 * been rendered as HTML (model formatting tags such as <b>/<sup> and server widgets rely on it).
 */
describe("markup quoted in model prose shows as literal text", () => {
    const SENTENCE = `The value '${IMG}' starts with a tag, and only the region starting with "<img" matches.`;
    const html = (s: string) => {
        const out = document.createElement("div");
        out.innerHTML = s;
        return out;
    };

    it("literalMarkup escapes disallowed, unknown and unclosed tags but keeps formatting tags and entities", () => {
        expect(literalMarkup(`a ${IMG} b`)).toBe("a &lt;img src=x onerror=window.__xss=1> b");
        expect(literalMarkup(`starts with "<img" here`)).toBe('starts with "&lt;img" here');
        expect(literalMarkup(`${SCRIPT}<iframe src="https://e.org"></iframe><region>x</region><!-- c -->`)).toBe(
            '&lt;script>window.__xss=2&lt;/script>&lt;iframe src="https://e.org">&lt;/iframe>&lt;region>x&lt;/region>&lt;!-- c -->',
        );
        const kept = '<p><b>a</b><br/><strong>b</strong> <em>c</em> <code>d</code> <a href="https://e.org">e</a></p><ul><li>f</li></ul>';
        expect(literalMarkup(kept)).toBe(kept);
        expect(literalMarkup('<img src="https://e.org/favicon.ico" alt="">')).toBe('<img src="https://e.org/favicon.ico" alt="">');
        expect(literalMarkup("x &lt; y &amp; z")).toBe("x &lt; y &amp; z");
    });

    it("a markdown summary keeps the whole sentence with the quoted markup, renders no img and runs nothing", () => {
        const root = draw([{ type: "markdown", data: `${SENTENCE} Revenue was **1,234.50** for ${BOLD}.\n\n- one\n- two` }]);
        const box = root.querySelector("[data-chunk-markdown] .vp\\:sh-prose")!;
        expect(box.textContent).toContain(`The value '${IMG}' starts with a tag, and only the region starting with "<img" matches.`);
        expect(box.querySelector("img, script")).toBeNull();
        expect(box.querySelector("strong")?.textContent).toBe("1,234.50");
        // a <b> the model writes is formatting: it renders bold
        expect(box.querySelector("b")?.textContent).toBe("bold");
        expect([...box.querySelectorAll("li")].map((li) => li.textContent)).toEqual(["one", "two"]);
        expect(box.innerHTML).not.toContain("&amp;lt;");
        expect(box.textContent).not.toContain("&lt;");
        expect((window as any).__xss).toBeUndefined();
    });

    it("an html summary chunk with an unclosed quoted tag keeps the rest of the sentence", () => {
        const root = draw([{ type: "html", data: `<p>Only 1 of the 5 regions matches the '<img' prefix: <b>${"North"}</b> has none.</p>${IMG} after` }]);
        const box = root.querySelector("[data-chunk-html]")!;
        expect(box.textContent).toContain(`Only 1 of the 5 regions matches the '<img' prefix: North has none.${IMG} after`);
        expect(box.querySelector("b")?.textContent).toBe("North");
        expect(box.querySelector("img")).toBeNull();
        expect(box.innerHTML).not.toContain("&amp;lt;");
        expect((window as any).__xss).toBeUndefined();
    });

    it("deep-research slides: the cover, a finding's lead and body show the quoted markup as text", () => {
        const slides = slidesOf(
            [
                { type: "markdown", data: `## Sales revenue by region\n\n${SENTENCE}` },
                { type: "markdown", data: `### The odd region\n\nThe region '${IMG}' has <b>one</b> sale.\n\n- Value "<img" is not a region\n- ${SCRIPT}` },
            ] as any,
            { question: `show the region starting with "<img"`, title: "Sales" },
        ) as Array<any>;
        const cover = html(safeHtml(slides[0].answer));
        expect(cover.textContent).toContain(`The value '${IMG}' starts with a tag, and only the region starting with "<img" matches.`);
        const section = slides.find((s) => s.kind == "section");
        const lead = html(safeHtml(section.lead)),
            body = html(safeHtml(section.html));
        expect(lead.textContent?.trim()).toBe(`The region '${IMG}' has one sale.`);
        expect(lead.querySelector("b")?.textContent).toBe("one");
        expect([...body.querySelectorAll("li")].map((li) => li.textContent)).toEqual(['Value "<img" is not a region', SCRIPT]);
        for (const el of [cover, lead, body]) {
            expect(el.querySelector("img, script")).toBeNull();
            expect(el.innerHTML).not.toContain("&amp;lt;");
        }
        expect((window as any).__xss).toBeUndefined();
    });

    it("the WorkIQ answer shows the quoted markup as text with the sentence intact", () => {
        const out = html(
            safeHtml(
                answerHtmlOf([
                    { type: "markdown", data: `${SENTENCE} **Total** 1,234.50` },
                    { type: "html", data: `<p>Matches the '<img' region; <em>one</em> row.</p>` },
                ]),
            ),
        );
        expect(out.textContent).toContain(`The value '${IMG}' starts with a tag, and only the region starting with "<img" matches.`);
        expect(out.textContent).toContain("Matches the '<img' region; one row.");
        expect(out.querySelector("strong")?.textContent).toBe("Total");
        expect(out.querySelector("em")?.textContent).toBe("one");
        expect(out.querySelector("img, script")).toBeNull();
        expect(out.innerHTML).not.toContain("&amp;lt;");
        expect((window as any).__xss).toBeUndefined();
    });

    it("the WorkIQ page answer (model-written HTML) keeps quoted markup as text and its formatting", () => {
        const out = html(modelHtml(`<p>The value <code>x</code> is '${IMG}' and "<img" too, <strong>1 row</strong>.</p>`));
        expect(out.textContent).toBe(`The value x is '${IMG}' and "<img" too, 1 row.`);
        expect(out.querySelector("code")?.textContent).toBe("x");
        expect(out.querySelector("strong")?.textContent).toBe("1 row");
        expect(out.querySelector("img")).toBeNull();
    });

    it("code in model markdown is escaped once", () => {
        const out = html(safeHtml(modelMarkdown("Run `<b>x</b>` and\n\n```\n<img src=x>\n```")));
        expect(out.querySelector("p code")?.textContent).toBe("<b>x</b>");
        expect(out.querySelector("pre code")?.textContent).toBe("<img src=x>\n");
        expect(out.innerHTML).not.toContain("&amp;lt;");
    });
});
