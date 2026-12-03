// Chapter · Build a composable data product on Databricks: compose a 360 from asset products → AI ontology → certify →
// one table of it: classification, quality report, lineage → ask it in PulseIQ with Deep research.
//   FFMPEG=… node demo/record-compose.mjs <maya token file> <out dir>
import fs from "fs";
import { open, click, glide, zoom, moveTo, type } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const NAME = "Fleet & Crew Readiness 360";
const ASSETS = [
    ["Airline Aircraft Fleet Reference", "Fleet Management"],
    ["Airline Aircraft Maintenance Event Log", "Maintenance"],
    ["Airline Crew Workforce Records", "Crew"],
    ["Airline Flight Crew Assignments", "Crew"],
    ["Airline Flight Operations Records", "Flight Operations"],
];
const TABLE_ASSET = "Airline Aircraft Maintenance Event Log";
const { browser, ctx, page, segments, fast, captions, say, finish } = await open({ base: BASE, tokenFile: tokFile, video: out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
const step = (name) => console.log(new Date().toISOString().slice(11, 19), "▸", name);
const shot = (name) => page.screenshot({ path: `${out}/${name}.png` }).catch(() => {});
const go = async (path) => {
    await say("");
    await page.goto(BASE + path, { waitUntil: "domcontentloaded" });
    await pause(4500);
};
const button = (name) => page.getByRole("button", { name, exact: typeof name == "string" }).first();
const cardOf = async (loc, minH = 120) =>
    (await loc.evaluateHandle((e, minH) => { let x = e; while (x && x.parentElement && x.getBoundingClientRect().height < minH) x = x.parentElement; return x; }, minH)).asElement();
/** the page's own fetch (the bearer is added to /api calls) */
const api = (path, init) => page.evaluate(async ({ path, init }) => { try { const r = await fetch("/api" + path, init); return r.ok ? await r.json().catch(() => null) : null; } catch { return null; } }, { path, init }).catch(() => null);
const openProduct = async () => {
    await go("/products");
    const q = page.locator("main input[type=search], main input[placeholder*=Search]").first();
    await click(page, q);
    await q.pressSequentially("Readiness", { delay: 40 });
    await pause(3000);
    await click(page, page.getByText(NAME, { exact: true }).first());
    await pause(3500);
};

try {
    // ---------------------------------------------------------------- 1. compose
    step("compose");
    await go("/products");
    await say("Reusable asset products: each Databricks table is published once, with an owner", 2500);
    await click(page, page.locator("main button:has-text('Add')").first());
    await pause(1500);
    await say("Compose a new 360 data product from them", 600);
    await click(page, page.getByText("Complete unified view").first());
    await pause(900);
    await type(page, page.getByPlaceholder("Name").first(), NAME, 45);
    await pause(500);
    // domain (a picker): open it and choose Fleet Management
    const domain = page.getByText("Select option").first();
    if (await domain.count()) {
        await click(page, domain);
        await pause(900);
        await click(page, page.getByText("Fleet Management", { exact: false }).last());
        await pause(700);
    }
    await type(page, page.getByPlaceholder("Description").first(), "Aircraft, maintenance and crew in one view: is the fleet ready to fly, and is the crew there to fly it?", 18);
    await say("Five Databricks assets: fleet, maintenance, crew, crew assignments and flights", 300);
    // one picker for all five: search, pick, next; then Done
    await click(page, button("Add asset"));
    await pause(700);
    const search = page.getByPlaceholder(/Search assets/).last();
    for (const [name, domainHint] of ASSETS) {
        await search.fill("");
        await search.pressSequentially(name.split(" ").slice(1, 4).join(" "), { delay: 28 });
        await pause(1400);
        const hit = page.locator("div, li, button").filter({ hasText: name }).filter({ hasText: domainHint }).last();
        await click(page, (await hit.count()) ? hit : page.getByText(name, { exact: true }).last(), 300);
        await pause(800);
    }
    await click(page, button("Done"));
    await pause(900);
    // the approver list shows every user (real people too): this part is cut from the video (speed 0)
    await say("");
    await fast(0, async () => {
        await button("Add approver").click();
        await pause(500);
        const who = page.getByPlaceholder("Search").last();
        await who.fill("Alex Morgan");
        await pause(1200);
        await page.getByText("Alex Morgan", { exact: true }).first().click();
        await pause(500);
        // close the picker by clicking the dialog's title (Escape would close the whole dialog)
        await page.getByText("Publish product", { exact: true }).first().click().catch(() => {});
        await pause(600);
    });
    console.log("approver added:", await page.getByText(/Approval tiers\s*-\s*1/).count());
    await shot("compose-filled");
    await click(page, button(/^Save/));
    await say("⏩ Saved: discovering relationships and drafting the ontology with AI (sped up)");
    // wait for the new product's ontology (the page's own API)
    let pid = null;
    await fast(10, async () => {
        for (let i = 0; i < 120 && !pid; i++) {
            const list = await api("/products?limit=300");
            const rows = list?.data ?? list ?? [];
            pid = (Array.isArray(rows) ? rows : rows.items ?? []).find((p) => p.name == NAME)?.id ?? null;
            if (!pid) await pause(2000);
        }
        for (let i = 0; i < 160; i++) {
            const o = await api(`/products/${pid}/ontology`);
            const ents = o?.entities ?? o?.data?.entities ?? o?.content?.entities ?? [];
            if (Array.isArray(ents) && ents.length >= 3) break;
            await pause(5000);
        }
    });
    console.log("product", pid);

    // ---------------------------------------------------------------- 2. ontology + certify
    step("ontology");
    await openProduct();
    await click(page, page.locator(".ExpanderPanel > button.vp\\:absolute").first());
    await pause(3500);
    await say("The AI-drafted ontology: aircraft, maintenance events, crew, assignments and flights", 5000);
    // review each AI-suggested entity (Certify is enabled once all are reviewed)
    const onto = await api(`/products/${pid}/ontology`);
    const names = (onto?.entities ?? onto?.data?.entities ?? onto?.content?.entities ?? []).map((e) => e.name).filter(Boolean);
    console.log("entities", names.join(", "));
    await say("⏩ The owner reviews each AI-suggested entity (sped up)");
    await fast(3, async () => {
        for (const n of names) {
            const node = page.getByText(n, { exact: true }).last();
            if (!(await node.count())) continue;
            await click(page, node, 250);
            await pause(700);
            const mark = page.getByRole("button", { name: "Mark reviewed" }).first();
            if (await mark.count() && await mark.isEnabled()) { await click(page, mark, 200); await pause(900); }
        }
    });
    const certify = page.getByRole("button", { name: /Certify ontology/ }).first();
    if (await certify.count() && await certify.isEnabled()) {
        await say("Then certifies it", 300);
        await click(page, certify);
        await pause(3000);
        const badge = page.getByText(/Certified by/).first();
        if (await badge.count()) { await zoom(page, badge, 1.8); await pause(2600); await zoom(page, null); }
    }
    await shot("ontology");
    // back to the product's details
    await click(page, page.locator(".ExpanderPanel > button.vp\\:absolute").first()).catch(() => {});
    await pause(1500);

    // ---------------------------------------------------------------- 3. one table of the 360
    step("table");
    const asset = page.locator(".ProductDetails").getByText(TABLE_ASSET, { exact: true }).first();
    await asset.scrollIntoViewIfNeeded();
    await say("Open one of its tables: the maintenance event log", 400);
    await click(page, asset);
    await pause(3000);
    await click(page, page.getByText("maintenance_event", { exact: true }).first());
    await pause(3500);
    await say("Every column classified: identifier, date, location, measure, sensitivity", 600);
    const cols = page.getByText("Classification", { exact: true }).first();
    if (await cols.count()) {
        await cols.evaluate((e) => e.scrollIntoView({ block: "start" }));
        await pause(500);
        await zoom(page, await cardOf(cols, 400), 1.25);
        await pause(3500);
        await zoom(page, null);
    }

    // ---------------------------------------------------------------- 4. quality
    step("quality");
    await click(page, page.getByRole("tab", { name: /Quality/ }).first().or(page.getByText("Quality", { exact: true }).last()));
    await pause(2000);
    await say("Data quality for this table: create a quality report", 400);
    await click(page, button(/Create quality report/));
    await pause(2500);
    await shot("quality-wizard-1");
    // the guided set-up: report → columns → schedule; keep the suggested choices
    // Report → Columns (the suggested checks) → Schedule → Create quality report (produces the first report now)
    await click(page, page.getByRole("button", { name: "Next", exact: true }).last(), 500);
    await pause(2200);
    await say("16 checks suggested from each column's classification", 4200);
    await click(page, page.getByRole("button", { name: "Next", exact: true }).last(), 500);
    await pause(2000);
    await say("Runs every day, and the first report now", 2500);
    await click(page, page.getByRole("button", { name: /Create quality report/ }).last(), 500);
    await pause(3000);
    // the first run: start it explicitly (the "produce the first report now" run doesn't always start)
    const runNow = page.getByRole("button", { name: /Run now/ }).first();
    if (await page.getByText(/No report has run yet/).count()) await click(page, runNow, 400);
    await say("⏩ Profiling 8K rows on Databricks and checking each column (sped up)");
    await fast(10, () => page.waitForFunction(() => /checks passing|reports? since/i.test(document.body.textContent || ""), null, { timeout: 420000, polling: 2000 }).catch(() => {}));
    await pause(1500);
    await shot("quality-report");
    await say("The report: an AI bottom line, row growth, blanks, duplicates and the checks that failed", 5000);
    await glide(page, 1700, 500, 600);
    await pause(2500);

    // ---------------------------------------------------------------- 5. lineage
    step("lineage");
    // the table's ⋯ menu → Lineage (retry: the first click can land while the panel is still settling)
    // the panel header's ⋯ (the top-most dots button on screen; others further down open other menus)
    const more = (await page.evaluateHandle(() => [...document.querySelectorAll("button")]
        .filter((b) => b.querySelector("i[class*='tabler--dots']") && b.getBoundingClientRect().height > 0)
        .sort((a, b) => a.getBoundingClientRect().top - b.getBoundingClientRect().top || b.getBoundingClientRect().left - a.getBoundingClientRect().left)[0])).asElement();
    for (let i = 0; i < 3; i++) {
        await click(page, more, 300);
        // isVisible() doesn't wait: wait for the menu item properly before deciding to retry
        if (await page.getByText("Lineage", { exact: false }).last().waitFor({ state: "visible", timeout: 3500 }).then(() => true).catch(() => false)) break;
        await page.mouse.click(700, 400);
        await pause(800);
    }
    await click(page, page.getByText("Lineage", { exact: false }).last());
    await pause(6000);
    await say("Lineage from Unity Catalog: the job that writes it, and the tables built from it", 5000);
    const colToggle = page.getByText("Column lineage", { exact: true }).first();
    if (await colToggle.count()) {
        await click(page, colToggle);
        await pause(3500);
        await say("Column lineage: how each column flows into the quarantine and downstream tables", 5000);
    }
    await shot("lineage");

    // ---------------------------------------------------------------- 6. ask the product itself (its own chat), with Deep research
    step("ask");
    await go("/products");
    const q2 = page.locator("main input[type=search], main input[placeholder*=Search]").first();
    await click(page, q2);
    await q2.fill("Readiness"); // fill, then let the list settle (typing re-renders the cards under the cursor)
    await pause(3500);
    await say("Ask the product itself: its menu → PulseIQ", 400);
    const cardBox = await page.locator("main").getByText(NAME, { exact: true }).first().evaluateHandle((e) => { let x = e; while (x && !x.querySelector("i[class*='tabler--dots']")) x = x.parentElement; return x; });
    const cardDots = await cardBox.asElement().$("button:has(i[class*='tabler--dots'])");
    const db = await cardDots.boundingBox();
    // the card's menu opens on hover (a click after hovering closes it again)
    if (db) await moveTo(page, db.x + db.width / 2, db.y + db.height / 2);
    await pause(1500);
    if ((await page.getByText("PulseIQ", { exact: true }).count()) < 2) { await cardDots.click(); await pause(1500); }
    // the menu's items are added last to the page: its PulseIQ is the last one (the top navigation's comes first)
    await click(page, page.getByText("PulseIQ", { exact: true }).last());
    // the product's chat opens as a drawer titled PulseIQ with the product pinned
    await page.getByText("Product:", { exact: false }).last().waitFor({ state: "visible", timeout: 15000 });
    await pause(4000);
    await say("Its own chat: suggestions come from the product's certified KPIs", 3500);
    await click(page, page.getByRole("button", { name: "Deep research" }).last());
    await pause(600);
    await type(page, page.locator("textarea").last(), "Which aircraft had the most maintenance events, and is the crew assigned to them still available?", 30);
    await page.keyboard.press("Enter");
    await say("⏩ Deep research: planning, querying the certified ontology, cross-checking (sped up)");
    // done when the research report is in the drawer (live, or recovered from the saved chat if the connection dropped)
    await fast(16, () => page.waitForFunction(() => {
        const ta = [...document.querySelectorAll("textarea")].at(-1);
        return /research steps/i.test(document.body.textContent || "") && !/Working|Writing|Researching/i.test(ta?.placeholder || "");
    }, null, { timeout: 1200000, polling: 2000 }));
    await pause(1500);
    await say("A cited answer from the product built minutes ago, traced through its certified ontology", 4500);
    for (let i = 0; i < 6; i++) { await glide(page, 1100, 450, 520); await pause(2300); }
    await say("With the figures, charts and the evidence behind them", 3000);
    for (let i = 0; i < 3; i++) { await glide(page, 1100, 450, 520); await pause(2000); }
} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await shot("failed");
}
await say("");
fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
console.log("video", await finish(process.env.FFMPEG));
await ctx.close().catch(() => {});
await browser.close();
process.exit(0);
