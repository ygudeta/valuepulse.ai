// PulseIQ pilot: chat answer with the live ontology path and a map, then Work mode (brief + deck), then WorkIQ on your storage.
//   node demo/record-pulseiq.mjs <maya token file> <out dir>
import fs from "fs";
import { open, click, type, glide } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, ctx, page, segments, fast, captions, say } = await open({ base: BASE, tokenFile: tokFile, video: out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
const idle = async (timeout = 400000) => {
    // the composer stops saying "Working…" when an answer or a file is done
    await page.waitForFunction(() => !/Working|Writing|Researching/i.test(document.querySelector("textarea")?.placeholder || ""), null, { timeout });
};

const step = (name) => console.log(new Date().toISOString().slice(11, 19), "▸", name);
try {
await page.goto(BASE + "/", { waitUntil: "load" });
await pause(3500);
await say("ValuePulse · the open-source context engine for enterprise data", 3500);
await say("PulseIQ · ask in plain English, across governed data products", 2500);

step("chat");
// 1. Chat: airports on a map, with the ontology path shown while it thinks
await type(page, "textarea", process.env.Q1 || "In Airline 360, where are the 10 airports with the most delayed departures? Put them on a map using their latitude and longitude");
await pause(600);
await page.keyboard.press("Enter");
await say("⏩ Routing the question to the Airline 360 data product (sped up)");
// the ontology path shows while it thinks; a quick (or cached) answer can arrive first
const first = await fast(6, () => Promise.race([
    page.waitForSelector("[data-onto-node]", { timeout: 300000 }).then(() => "graph"),
    page.waitForSelector("[data-ranking], [data-chunk-tabs]", { timeout: 300000 }).then(() => "answer"),
]));
if (first == "graph") {
    await say("Under the hood: the question is traced through the Airline 360 ontology");
    await pause(5000);
    await say("⏩ Planning the query and counting on Databricks (sped up)");
    await fast(8, async () => { await page.waitForSelector("[data-ranking], [data-chunk-tabs]", { timeout: 300000 }); await idle(); });
} else {
    await idle();
}
await pause(800);
await say("Traced through the Airline 360 ontology: the answer, ranked, with what it is based on", 4500);
// the traced answer opens on the map when the question asks for one; the classic answer has a Map tab
const rankMap = page.locator("[data-ranking-map]").first();
if (!(await rankMap.count())) {
    const mapTab = page.locator("[data-chunk-tabs] nav button", { hasText: "Map" }).first();
    if (await mapTab.count()) await click(page, mapTab);
}
await pause(1000);
// the traced answer already shows the map large; the map's canvas sits over its expand button, so no expand
const mapArea = page.locator("[data-ranking-map], [data-chunk-tabs] [data-tab-active]").first();
if (await mapArea.count()) { await mapArea.scrollIntoViewIfNeeded(); await page.mouse.move(1415, 300, { steps: 24 }); }
await say("Latitude and longitude from the airport table, plotted on a map", 6000);
if (first != "graph") {
    const head = page.locator("button", { hasText: /Ontology path|Reasoning|thought process/i }).first();
    if (await head.count()) {
        await head.scrollIntoViewIfNeeded();
        await click(page, head);
        await pause(1200);
        if (await page.locator("[data-onto-node]").count()) {
            await page.locator("[data-onto-node]").first().scrollIntoViewIfNeeded();
            await say("Under the hood: the question was traced through the Airline 360 ontology", 5500);
        }
    }
}
// how the answer was traced: the entities and counts along the ontology path
const traced = page.getByText("How we traced it", { exact: false }).first();
if (await traced.count()) {
    await traced.scrollIntoViewIfNeeded();
    await page.mouse.move(700, 450, { steps: 12 });
    await say("How it was traced: 45 airports → delayed flights, joined through the ontology", 5000);
}

step("work");
// 2. Work mode (a new chat in Work mode): the same data becomes a Word brief, then a deck
await say("Work mode · turn data into documents your team can use", 2500);
await click(page, page.locator("a, button").filter({ hasText: /^\s*New chat/ }).first());
await pause(1500);
await click(page, page.locator("button").filter({ hasText: /^\s*Work\s*$/ }).first(), 400, { escape: true });
await pause(1000);
const cards = () => page.locator("button", { hasText: "Save to WorkIQ" }).count();
const before = await cards();
await type(page, "textarea", process.env.Q2 || "Write a one-page executive brief from the Airline 360 data only, no web research: delayed departures by airport, the worst airports, and the operational takeaways.", 22);
await page.keyboard.press("Enter");
await say("⏩ Querying Airline 360 and writing the brief (sped up)");
await fast(16, () => page.waitForFunction((n) => [...document.querySelectorAll("button")].filter((x) => /Save to WorkIQ/.test(x.textContent || "")).length > n, before, { timeout: 600000, polling: 2000 }));
await pause(1500);
await say("A Word document with KPI tiles, charts and sources, built from real query results", 5000);
await glide(page, 1130, 470, 1300);
await pause(1000);

const slides = page.locator("button").filter({ hasText: /^\s*Slides\s*$/ }).first();
if (await slides.count()) await click(page, slides);
const before2 = await cards();
await type(page, "textarea", "Turn this brief into a 5-slide deck for the operations leadership team.", 24);
await page.keyboard.press("Enter");
await say("⏩ Building the PowerPoint deck (sped up)");
await fast(16, () => page.waitForFunction((n) => [...document.querySelectorAll("button")].filter((x) => /Save to WorkIQ/.test(x.textContent || "")).length > n, before2, { timeout: 600000, polling: 2000 }));
await pause(1500);
await say("…and a native PowerPoint deck with editable charts", 5000);
await glide(page, 1130, 470, 900);

step("save");
// 3. Save both to WorkIQ: they are stored in your own cloud storage
const saveButtons = page.locator("[data-chat-history] button, main button").filter({ hasText: /^\s*Save to WorkIQ\s*$/ });
for (let i = 0; i < Math.min(2, await saveButtons.count()); i++) {
    await click(page, saveButtons.nth(i));
    await pause(2000);
    const confirm = page.locator("[role=dialog] button, dialog button").filter({ hasText: /^\s*(Save|Save here|Done)\s*$/ }).first();
    if (await confirm.count()) { await click(page, confirm); await pause(1500); }
}
await say("Saved to WorkIQ", 2000);
// the saved brief in WorkIQ: what it was built from (lineage) and where the file lives (the ADLS path)
await page.goto(BASE + "/workiq", { waitUntil: "domcontentloaded" });
await pause(3000);
await click(page, page.locator("a, button, li").filter({ hasText: /^\s*My files\s*$/ }).first());
await pause(1800);
await page.locator("tr [data-workiq-name]").filter({ hasText: /^\s*PulseIQ\s*$/ }).first().dblclick();
await pause(1500);
await page.locator("tr [data-workiq-name]").filter({ hasText: /^\s*Documents\s*$/ }).first().dblclick();
await pause(1800);
await say("The brief in WorkIQ · My files › PulseIQ › Documents", 2500);
// newest first, then select it (a click on its row; Escape would clear the selection)
const sort = page.locator("button").filter({ hasText: /^\s*Modified/ }).first();
const brief = page.locator("tbody tr").filter({ hasText: /\.docx/ }).first();
await click(page, brief.locator("td").nth(3));
await pause(800);
const det = page.locator('button[title="Details"]').first();
if (await det.count() && !(await det.evaluate((x) => x.className.includes("btn-active")))) await click(page, det);
await pause(2500);
const built = page.locator("[data-workiq-details] h4").filter({ hasText: /Built from/ }).first();
if (await built.count()) {
    await built.scrollIntoViewIfNeeded();
    const bb = await built.boundingBox(); if (bb) await page.mouse.move(bb.x + 120, bb.y + 40, { steps: 22 });
    await say("Built from: the Airline 360 data product and the tables its figures came from", 5500);
}
const store = page.locator("[data-workiq-details] code").first();
if (await store.count()) {
    await store.scrollIntoViewIfNeeded();
    const sb = await store.boundingBox(); if (sb) await page.mouse.move(sb.x + 140, sb.y + sb.height / 2, { steps: 22 });
    await say("Stored in Azure Data Lake Storage: the file's path in your storage account", 6000);
}
} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await page.screenshot({ path: `${out}/failed.png` }).catch(() => {});
}
await say("");
fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
const video = page.video();
await ctx.close();
console.log("video", await video.path());
await browser.close();
process.exit(0);
