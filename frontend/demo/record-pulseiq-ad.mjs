// Chapter · PulseIQ ("ask anything"): a web question with citations, the same chat on company data, deep research,
// then "make it a deck".   FFMPEG=… node demo/record-pulseiq.mjs <maya token file> <out dir>   (REHEARSE=1: screenshots)
import fs from "fs";
import { open, click, zoom, moveTo, glide } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const REHEARSE = !!process.env.REHEARSE;
const { browser, ctx, page, segments, fast, captions, say, finish } = await open({ base: BASE, tokenFile: tokFile, video: REHEARSE ? undefined : out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
let n = 0;
const step = async (name) => { console.log(new Date().toISOString().slice(11, 19), "▸", name); if (REHEARSE) await page.screenshot({ path: `${out}/${String(++n).padStart(2, "0")}-${name}.png` }); };
const section = async (name, fn) => {
    if (process.env.ONLY_WORK && name != "work") return;
    try { await fn(); }
    catch (e) { console.log("SKIPPED", name + ":", String(e.message || e).split("\n")[0]); await page.screenshot({ path: `${out}/skipped-${name}.png` }).catch(() => {}); }
};
const box = () => page.locator("textarea:visible").last();
/** an answer is done when the input no longer says "Working…" and the text has settled */
const answered = async (max = 240000, quiet = 4000) => {
    const t0 = Date.now();
    await pause(3000);
    while (Date.now() - t0 < max) {
        await pause(1500);
        const working = await page.evaluate(() => [...document.querySelectorAll("textarea")].some((t) => t.offsetParent && /^Working/i.test(t.placeholder || "")));
        if (!working) break;
    }
    let last = -1;
    for (let i = 0; i < 20; i++) { const len = await page.evaluate(() => document.body.innerText.length); if (len == last) break; last = len; await pause(quiet / 2); }
};
/** the + menu's Web Search switch */
const webSearch = async () => {
    await click(page, page.locator("button.vp\\:btn-circle:visible").first());
    await pause(1000);
    await click(page, page.getByText("Web Search", { exact: true }).last());
    await pause(800);
    await page.mouse.click(700, 200);
    await pause(600);
};
const ask = async (text, { speed = 6, max = 240000, quiet = 9000 } = {}) => {
    await click(page, box());
    await box().type(text, { delay: 28 });
    await pause(600);
    await page.keyboard.press("Enter");
    await fast(speed, () => answered(max, quiet));
};
const toEnd = async () => { await page.evaluate(() => { const els = [...document.querySelectorAll("*")].filter((e) => e.scrollHeight > e.clientHeight + 40 && /(auto|scroll)/.test(getComputedStyle(e).overflowY)); els.sort((a, b) => b.clientHeight - a.clientHeight); els[0]?.scrollTo({ top: els[0].scrollHeight, behavior: "smooth" }); }); await pause(1500); };

try {
    await fast(0, async () => { await page.goto(BASE + "/", { waitUntil: "domcontentloaded" }); await pause(9000); });
    await step("home");

    // 1. a web question
    await section("web", async () => {
        await say("Start with a question: turn on web search and ask", 300);
        await webSearch();
        await ask("What's driving US airline delays this winter? Keep it short, with sources.", { speed: 6 });
        await say("PulseIQ searches the web and cites every claim", 300);
        await step("web-answer");
        await pause(4000);
    });

    // 2. the same chat, on the company's own data
    await section("company", async () => {
        await webSearch();  // off again: the company's data
        await say("Then it checks your company's own data, in the same chat", 300);
        await ask("Now our own data: using US Airline Operations 360, which airports have the worst average departure delays?", { speed: 6 });
        await step("company-answer");
        await pause(2000);
        await pause(3000);
        await toEnd();
        await step("company-end");
        await pause(3000);
    });

    // 3. deep research
    await section("deep", async () => {
        const deep = page.getByRole("button", { name: /Deep research/ }).first();
        await click(page, deep);
        await pause(1200);
        await step("deep-on");
        await say("Deep research: a plan, many sources and your data, in one report", 300);
        await ask("Why are SFO departure delays so high in the evening, and what have airlines done elsewhere to cut late-aircraft delays? Use our flight data and the web.", { speed: 14, max: 900000, quiet: 20000 });
        await step("deep-done");
        await pause(3000);
        // the research's evidence cards: each view of a step, every number traceable
        const card = page.locator("[data-chunk-tabs]").first();
        if (await card.count()) {
            await card.evaluate((e) => e.scrollIntoView({ block: "start", behavior: "smooth" }));
            await pause(2500);
            await step("card");
            const names = await card.locator("[data-card-head] nav button").allInnerTexts();
            console.log("CARD TABS", names.join(" | "));
            const say4 = { table: "Table: the rows behind the chart", sql: "SQL: the exact query PulseIQ ran on BigQuery",
                ontology: "Ontology: the business path it followed through the data", lineage: "Lineage: from the data product down to the source tables" };
            for (let i = 0; i < names.length; i++) {
                const key = Object.keys(say4).find((k) => names[i].toLowerCase().includes(k));
                if (!key) continue;
                await say(say4[key], 300);
                await click(page, card.locator("[data-card-head] nav button").nth(i));
                await pause(4200);
                await step("tab-" + key);
            }
            await click(page, card.locator("[data-card-head] nav button").first()).catch(() => {});
            await pause(1500);
        } else console.log("no tabbed card");
    });

    // 4. turn it into a deck: the answer's Slides action
    await section("deck", async () => {
        await say("From answer to deliverable: one click makes it a deck, with charts from the data", 300);
        await click(page, page.getByRole("button", { name: /^Slides$/ }).last());
        // the deck preview opens at once: wait for the slide and the filmstrip pictures, then walk a few slides
        await page.locator("[data-slides-stage]").waitFor({ timeout: 30000 });
        await pause(3500);
        await step("deck");
        const thumbs = page.locator("[data-slides-thumbs] button");
        const count = await thumbs.count();
        for (const k of [1, 3, 4].filter((k) => k < count)) {
            await click(page, thumbs.nth(k));
            await pause(3200);
        }
        await step("deck-walk");
        await page.keyboard.press("Escape");
        await pause(1200);
    });
    // 5. Work mode: a finished file, researched and written
    await section("work", async () => {
        if (process.env.ONLY_WORK) await fast(0, async () => { await page.goto(BASE + "/", { waitUntil: "domcontentloaded" }); await pause(9000); });
        else await fast(0, async () => { await page.goto(BASE + "/", { waitUntil: "domcontentloaded" }); await pause(8000); });
        await say("Work mode: ask for a finished file instead of an answer", 300);
        await click(page, page.locator("[data-mode-switch] [role=tab]").filter({ hasText: "Work" }).first());
        await pause(2000);
        await step("work-mode");
        const fmt = page.locator("button, [role=tab], [role=radio]").filter({ hasText: /^\s*Document\s*$/ }).first();
        if (await fmt.isVisible().catch(() => false)) { await click(page, fmt); await pause(1000); }
        const box = page.locator("textarea:visible").last();
        await click(page, box);
        await box.type("@US Airline", { delay: 70 });
        await pause(2200);
        const opt = page.getByText(/^US Airline Operations 360$/).last();
        if (await opt.isVisible().catch(() => false)) { await click(page, opt); await pause(800); } else console.log("no product picker");
        await box.type(" A one-page Word brief for the COO on SFO departure delays: what is driving them and what to do next.", { delay: 22 });
        await pause(600);
        await page.keyboard.press("Enter");
        await say("PulseIQ plans the storyline, researches the data and the web in parallel, then writes", 300);
        await fast(14, async () => {
            await pause(20000);
            await step("work-planning");
            for (let i = 0; i < 160; i++) {
                await pause(3000);
                const done = await page.evaluate(() => [...document.querySelectorAll("button, a")].some((b) => b.offsetParent && /^(Open in WorkIQ|Open|Download|Edit in WorkIQ)/.test(b.textContent.trim())) && ![...document.querySelectorAll("textarea")].some((t) => t.offsetParent && /^Working/i.test(t.placeholder || "")));
                if (done) break;
            }
            await pause(5000);
        });
        await step("work-done");
        await say("A finished Word document: KPI tiles, editable charts and a 'Based on' line under every visual", 300);
        await pause(5000);
        await toEnd();
        await step("work-end");
        await pause(3000);
    });
    await say("PulseIQ. Your company's data and the whole web, in one answer", 4500);
} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await page.screenshot({ path: `${out}/failed.png` }).catch(() => {});
}
await say("");
if (!REHEARSE) {
    fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
    fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
    console.log("video", await finish(process.env.FFMPEG));
}
await ctx.close().catch(() => {});
await browser.close();
process.exit(0);
