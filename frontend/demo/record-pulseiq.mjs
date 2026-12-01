// PulseIQ pilot: chat answer with the live ontology path and a map, then Work mode (brief + deck), then WorkIQ on your storage.
//   node demo/record-pulseiq.mjs <maya token file> <out dir>
import fs from "fs";
import { open, caption, click, type } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, ctx, page, segments, fast } = await open({ base: BASE, tokenFile: tokFile, video: out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
const idle = async (timeout = 400000) => {
    // the composer stops saying "Working…" when an answer or a file is done
    await page.waitForFunction(() => !/Working|Writing|Researching/i.test(document.querySelector("textarea")?.placeholder || ""), null, { timeout });
};

const step = (name) => console.log(new Date().toISOString().slice(11, 19), "▸", name);
try {
await page.goto(BASE + "/", { waitUntil: "load" });
await pause(3500);
await caption(page, "ValuePulse · the open-source context engine for enterprise data", 3500);
await caption(page, "PulseIQ · ask in plain English, across governed data products", 2500);

step("chat");
// 1. Chat: airports on a map, with the ontology path shown while it thinks
await type(page, "textarea", process.env.Q1 || "In Airline 360, where are the 10 airports with the most delayed departures? Put them on a map using their latitude and longitude");
await pause(600);
await page.keyboard.press("Enter");
await caption(page, "⏩ Routing the question to the Airline 360 data product (sped up)");
// the ontology path shows while it thinks; a quick (or cached) answer can arrive first
const first = await fast(6, () => Promise.race([
    page.waitForSelector("[data-onto-node]", { timeout: 300000 }).then(() => "graph"),
    page.waitForSelector("[data-ranking], [data-chunk-tabs]", { timeout: 300000 }).then(() => "answer"),
]));
if (first == "graph") {
    await caption(page, "Under the hood: the question is traced through the Airline 360 ontology");
    await pause(5000);
    await caption(page, "⏩ Planning the query and counting on Databricks (sped up)");
    await fast(8, async () => { await page.waitForSelector("[data-ranking], [data-chunk-tabs]", { timeout: 300000 }); await idle(); });
} else {
    await idle();
}
await pause(800);
await caption(page, "Traced through the Airline 360 ontology: the answer, ranked, with what it is based on", 4500);
// the traced answer opens on the map when the question asks for one; the classic answer has a Map tab
const rankMap = page.locator("[data-ranking-map]").first();
if (!(await rankMap.count())) {
    const mapTab = page.locator("[data-chunk-tabs] nav button", { hasText: "Map" }).first();
    if (await mapTab.count()) await click(page, mapTab);
}
await pause(1000);
// the traced answer already shows the map large; the map's canvas sits over its expand button, so no expand
const mapArea = page.locator("[data-ranking-map], [data-chunk-tabs] [data-tab-active]").first();
if (await mapArea.count()) { await mapArea.scrollIntoViewIfNeeded(); const b = await mapArea.boundingBox(); if (b) await page.mouse.move(b.x + b.width * 0.55, b.y + b.height * 0.45, { steps: 20 }); }
await caption(page, "Latitude and longitude from the airport table, plotted on a map", 6000);
if (first != "graph") {
    const head = page.locator("button", { hasText: /Ontology path|Reasoning|thought process/i }).first();
    if (await head.count()) {
        await head.scrollIntoViewIfNeeded();
        await click(page, head);
        await pause(1200);
        if (await page.locator("[data-onto-node]").count()) {
            await page.locator("[data-onto-node]").first().scrollIntoViewIfNeeded();
            await caption(page, "Under the hood: the question was traced through the Airline 360 ontology", 5500);
        }
    }
}
// how the answer was traced: the entities and counts along the ontology path
const traced = page.getByText("How we traced it", { exact: false }).first();
if (await traced.count()) {
    await traced.scrollIntoViewIfNeeded();
    await page.mouse.move(700, 450, { steps: 12 });
    await caption(page, "How it was traced: 45 airports → delayed flights, joined through the ontology", 5000);
}

step("work");
// 2. Work mode (a new chat in Work mode): the same data becomes a Word brief, then a deck
await caption(page, "Work mode · turn data into documents your team can use", 2500);
await click(page, page.locator("a, button").filter({ hasText: /^\s*New chat/ }).first());
await pause(1500);
await click(page, page.locator("button").filter({ hasText: /^\s*Work\s*$/ }).first());
await pause(1000);
const cards = () => page.locator("button", { hasText: "Save to WorkIQ" }).count();
const before = await cards();
await type(page, "textarea", process.env.Q2 || "Write a one-page executive brief from the Airline 360 data only, no web research: delayed departures by airport, the worst airports, and the operational takeaways.", 22);
await page.keyboard.press("Enter");
await caption(page, "⏩ Querying Airline 360 and writing the brief (sped up)");
await fast(16, () => page.waitForFunction((n) => [...document.querySelectorAll("button")].filter((x) => /Save to WorkIQ/.test(x.textContent || "")).length > n, before, { timeout: 600000, polling: 2000 }));
await pause(1500);
await caption(page, "A Word document with KPI tiles, charts and sources, built from real query results", 5000);
await page.mouse.move(1100, 450, { steps: 15 });
for (let i = 0; i < 6; i++) { await page.mouse.wheel(0, 240); await pause(700); }
await pause(1000);

const slides = page.locator("button").filter({ hasText: /^\s*Slides\s*$/ }).first();
if (await slides.count()) await click(page, slides);
const before2 = await cards();
await type(page, "textarea", "Turn this brief into a 5-slide deck for the operations leadership team.", 24);
await page.keyboard.press("Enter");
await caption(page, "⏩ Building the PowerPoint deck (sped up)");
await fast(16, () => page.waitForFunction((n) => [...document.querySelectorAll("button")].filter((x) => /Save to WorkIQ/.test(x.textContent || "")).length > n, before2, { timeout: 600000, polling: 2000 }));
await pause(1500);
await caption(page, "…and a native PowerPoint deck with editable charts", 5000);
await page.mouse.move(1100, 450, { steps: 15 });
for (let i = 0; i < 4; i++) { await page.mouse.wheel(0, 260); await pause(800); }

step("save");
// 3. Save both to WorkIQ: they are stored in your own cloud storage
const saveButtons = page.locator("[data-chat-history] button, main button").filter({ hasText: /^\s*Save to WorkIQ\s*$/ });
for (let i = 0; i < Math.min(2, await saveButtons.count()); i++) {
    await click(page, saveButtons.nth(i));
    await pause(2000);
    const confirm = page.locator("[role=dialog] button, dialog button").filter({ hasText: /^\s*(Save|Save here|Done)\s*$/ }).first();
    if (await confirm.count()) { await click(page, confirm); await pause(1500); }
}
await caption(page, "Saved to WorkIQ", 2000);
await page.goto(BASE + "/workiq", { waitUntil: "domcontentloaded" });
await pause(3000);
const mine = page.locator("a, button, li").filter({ hasText: /^\s*My files\s*$/ }).first();
if (await mine.count()) { await click(page, mine); await pause(2500); }
await caption(page, "WorkIQ · documents, sheets and decks, next to the data they came from", 5000);
await page.goto(BASE + "/connections", { waitUntil: "domcontentloaded" });
await pause(3000);
const store = page.locator("[data-workiq-storage]").first();
if (await store.count()) { await store.scrollIntoViewIfNeeded(); const bb = await store.boundingBox(); if (bb) await page.mouse.move(bb.x + 160, bb.y + 20, { steps: 14 }); }
await caption(page, "Stored in your own Azure storage account (ADLS) — not in a vendor's cloud", 5500);
await caption(page, "ValuePulse · open source", 3000);

} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await page.screenshot({ path: `${out}/failed.png` }).catch(() => {});
}
fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
const video = page.video();
await ctx.close();
console.log("video", await video.path());
await browser.close();
process.exit(0);
