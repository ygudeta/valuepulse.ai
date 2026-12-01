// PulseIQ pilot: chat answer with the live ontology path and a map, then Work mode (brief + deck), then WorkIQ on your storage.
//   node demo/record-pulseiq.mjs <maya token file> <out dir>
import fs from "fs";
import { open, caption, click, type } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { ctx, page, segments, fast } = await open({ base: BASE, tokenFile: tokFile, video: out });
const pause = (ms) => page.waitForTimeout(ms);
const idle = async (timeout = 400000) => {
    // the composer stops saying "Working…" when an answer or a file is done
    await page.waitForFunction(() => !/Working|Writing|Researching/i.test(document.querySelector("textarea")?.placeholder || ""), null, { timeout });
};

await page.goto(BASE + "/", { waitUntil: "load" });
await pause(3500);
await caption(page, "ValuePulse · the open-source context engine for enterprise data", 3500);
await caption(page, "PulseIQ · ask in plain English, across governed data products", 2500);

// 1. Chat: airports on a map, with the ontology path shown while it thinks
await type(page, "textarea", "Using Airline 360, show the 10 airports with the most delayed departures on a map, using each airport's latitude and longitude");
await pause(600);
await page.keyboard.press("Enter");
await caption(page, "⏩ Routing the question to the Airline 360 data product (sped up)");
await fast(6, () => page.waitForSelector("[data-onto-node]", { timeout: 180000 }));
await caption(page, "Under the hood: the question is traced through the Airline 360 ontology");
await pause(5000);
await caption(page, "⏩ Generating SQL and querying Databricks (sped up)");
await fast(8, async () => { await page.waitForSelector("[data-chunk-tabs]", { timeout: 300000 }); await idle(); });
await pause(800);
await caption(page, "A governed answer: key figures, a narrative, and what it is based on", 4500);
const mapTab = page.locator("[data-chunk-tabs] nav button", { hasText: "Map" }).first();
if (await mapTab.count()) {
    await click(page, mapTab);
    await pause(1500);
    const expand = page.locator('[data-chunk-tabs] button:has(i[class*="arrow-expand-01"])').first();
    if (await expand.count()) { await click(page, expand); }
    await caption(page, "Latitude and longitude from the airport table, plotted on a map", 5500);
    await page.keyboard.press("Escape");
    await pause(800);
}

// 2. Work mode: the same data becomes a Word brief, then a deck
await caption(page, "Work mode · turn the answer into documents your team can use", 2500);
const docChip = page.locator("button", { hasText: /^\s*Document\s*$/ }).first();
if (await docChip.count()) await click(page, docChip);
await type(page, "textarea", "Write a one-page executive brief from Airline 360 on airport departure delays: key figures, the worst airports, and what it means for operations.", 22);
await page.keyboard.press("Enter");
await caption(page, "⏩ Writing the brief from Airline 360 and cited web sources (sped up)");
await pause(4000);
await fast(16, () => idle());
await pause(1000);
await caption(page, "A Word document with KPI tiles, charts and sources, built from real query results", 5000);
const preview = page.locator("article, [data-doc-preview], iframe").last();
await page.mouse.move(1150, 500, { steps: 15 });
for (let i = 0; i < 6; i++) { await page.mouse.wheel(0, 260); await pause(700); }
await pause(1200);
const slidesChip = page.locator("button", { hasText: /^\s*Slides\s*$/ }).first();
if (await slidesChip.count()) await click(page, slidesChip);
await type(page, "textarea", "Turn this brief into a 5-slide deck for the operations leadership team.", 24);
await page.keyboard.press("Enter");
await caption(page, "⏩ Building the PowerPoint deck (sped up)");
await pause(4000);
await fast(16, () => idle());
await pause(1000);
await caption(page, "…and a native PowerPoint deck with editable charts", 5000);

// 3. Save to WorkIQ: files live in your own storage
const save = page.locator("button", { hasText: "Save to WorkIQ" }).first();
if (await save.count()) {
    await click(page, save);
    await pause(2500);
    const confirm = page.locator("[role=dialog] button, dialog button").filter({ hasText: /^\s*(Save|Save here)\s*$/ }).first();
    if (await confirm.count()) { await click(page, confirm); await pause(2500); }
}
await caption(page, "Saved to WorkIQ", 2500);
await page.goto(BASE + "/workiq", { waitUntil: "load" });
await pause(3500);
await caption(page, "WorkIQ · documents, sheets and decks, next to the data they came from", 4500);
await page.goto(BASE + "/connections", { waitUntil: "load" });
await pause(3000);
const store = page.locator("[data-workiq-storage]").first();
if (await store.count()) { await store.scrollIntoViewIfNeeded(); await page.mouse.move(700, 300, { steps: 12 }); }
await caption(page, "Stored in your own Azure storage account (ADLS) — not in a vendor's cloud", 6000);
await caption(page, "ValuePulse · open source", 3000);

fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
const video = page.video();
await ctx.close();
console.log("video", await video.path());
