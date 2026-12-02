// Chapter 2 · Hurricane day at Atlantic Air: detect (automation) → decide (DecisionIQ, solvers compared) → what-if →
// compare runs → same answer on every engine → publish → act (approve the proposed grounding).
//   FFMPEG=… node demo/record-decisioniq.mjs <maya token file> <out dir>
// Before a take: scratchpad demo/diq_reset.py (recreates the paused Tampa automation, undoes earlier approvals).
import fs from "fs";
import { open, click, glide, zoom, moveTo } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const PRODUCT = "US Airline Operations 360";
const BASE_SCENARIO = "/decisioniq/295/2b6c95f14b02444d";
const WHATIF_SCENARIO = "/decisioniq/295/098fe10928734fd3";
const { browser, ctx, page, segments, fast, captions, say, finish } = await open({ base: BASE, tokenFile: tokFile, video: out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
const step = (name) => console.log(new Date().toISOString().slice(11, 19), "▸", name);
/** captions end when the page changes (otherwise the last one stays up over the next page loading) */
const go = async (path) => {
    await say("");
    await page.goto(BASE + path, { waitUntil: "domcontentloaded" });
    await pause(4500);
};
/** the card around an element: its nearest ancestor at least minH px tall (zoom frames the whole card) */
const cardOf = async (loc, minH = 120) =>
    (await loc.evaluateHandle((e, minH) => { let x = e; while (x && x.parentElement && x.getBoundingClientRect().height < minH) x = x.parentElement; return x; }, minH)).asElement();
const button = (name) => page.getByRole("button", { name, exact: true }).first();
/** the product's certified ontology, full size */
const openOntology = async () => {
    await go("/products");
    await click(page, page.getByText(PRODUCT, { exact: false }).first());
    await pause(3500);
    await click(page, page.locator(".ExpanderPanel > button.vp\\:absolute").first());
    await pause(3000);
};
/** run the open scenario and wait for its result (the finished run opens by itself) */
const runScenario = async (label) => {
    const before = await page.locator("text=/by Maya Chen/").count();
    await click(page, button("Run"));
    await say(`⏩ ${label} (sped up)`);
    await fast(4, async () => {
        // the "Running · phase" banner appears, then goes when the finished run opens
        await page.waitForFunction(() => /Running/.test(document.body.textContent || ""), null, { timeout: 20000, polling: 250 }).catch(() => {});
        await page.waitForFunction(() => {
            const run = [...document.querySelectorAll("button")].find((b) => b.textContent?.trim() == "Run");
            return run && !run.disabled && !/Running/.test(document.body.textContent || "");
        }, null, { timeout: 300000, polling: 500 });
    });
    await pause(1200);
    return before;
};

try {
    // ---------------------------------------------------------------- 1. the trusted data
    step("product");
    await go("/products");
    await say("US Airline Operations 360: a certified data product on BigQuery", 1200);
    await click(page, page.getByText(PRODUCT, { exact: false }).first());
    await pause(3000);
    await click(page, page.locator(".ExpanderPanel > button.vp\\:absolute").first());
    await pause(2500);
    await say("Its ontology: flights, aircraft, airports and ground events, certified by the product's owner", 1000);
    const cert = page.getByText(/Certified by/).first();
    if (await cert.count()) { await zoom(page, cert, 1.7); await pause(3200); await zoom(page, null); }
    await pause(800);

    // ---------------------------------------------------------------- 2. detect
    step("detect");
    await click(page, button("Automations"));
    await pause(1800);
    await say("Detect: an automation watches the ontology for Tampa-based aircraft still in service", 1000);
    const card = page.locator("[data-automation]").filter({ hasText: "Tampa" }).first();
    await zoom(page, card, 1.45);
    await pause(3500);
    await zoom(page, null);
    const resume = card.getByRole("button", { name: "Resume" });
    if (await resume.count()) { await click(page, resume); await pause(1500); }
    await click(page, card.getByRole("button", { name: /Run now/ }));
    await say("It fires on 3 aircraft and proposes grounding each one for inspection", 4200);
    // close the Automations dialog with its own close button (Escape doesn't close it)
    await click(page, page.locator(".DialogControls").last().locator("button").last());
    await pause(1200);
    // Escape can close the ontology too: open it again if the Actions button is gone
    if (!(await page.getByRole("button", { name: /^Actions/ }).first().isVisible().catch(() => false))) await openOntology();
    const ab = await page.getByRole("button", { name: /^Actions/ }).first().boundingBox().catch(() => null);
    if (ab) await moveTo(page, ab.x + ab.width + 30, ab.y + ab.height / 2);
    await say("3 proposals now wait on Actions for a person to approve them", 3500);

    // ---------------------------------------------------------------- 3. decide
    step("decide");
    await go(BASE_SCENARIO);
    await say("Decide: re-plan the hurricane day with an optimisation model on the same data", 1500);
    await runScenario("Reading 3.3M flight rows from BigQuery and solving");
    await say("The same model on three solvers: all reach the same optimum", 800);
    const solvers = page.locator("[data-solver-compare]").first();
    await solvers.evaluate((e) => e.scrollIntoView({ block: "center" }));
    await pause(700);
    await zoom(page, solvers, 1.3);
    await pause(4200);
    await zoom(page, null);
    await say("Saves $548,385 against the baseline plan", 600);
    const saves = page.getByText(/saves \$/).first();
    await saves.evaluate((e) => e.scrollIntoView({ block: "center" }));
    await pause(700);
    await zoom(page, await cardOf(saves, 90), 1.6);
    await pause(3200);
    await zoom(page, null);

    // ---------------------------------------------------------------- 4. what-if
    step("what-if");
    await go(WHATIF_SCENARIO);
    await click(page, button("Setup"));
    await pause(1500);
    const levers = page.getByText("What-if levers", { exact: true }).first();
    await levers.evaluate((e) => e.scrollIntoView({ block: "start" }));
    await pause(800);
    await say("What if the storm lasts 2 hours longer? Ground stops +120 min, grounded aircraft +3 h", 800);
    await zoom(page, await cardOf(levers, 200), 1.45);
    await pause(4000);
    await zoom(page, null);
    await page.evaluate(() => window.scrollTo({ top: 0 }));
    await pause(600);
    await runScenario("Solving the longer storm");
    await pause(1500);

    // ---------------------------------------------------------------- 5. compare runs
    step("compare");
    await go("/decisioniq?tab=runs");
    await say("Compare the two plans side by side", 600);
    await click(page, page.locator("[data-compare-start]").first());
    await pause(800);
    const rows = page.locator("[data-run-list] [data-row]");
    await click(page, rows.nth(1), 350); // the base plan first (A), then the longer storm (B)
    await click(page, rows.nth(0), 350);
    await pause(600);
    await click(page, page.locator("[data-compare-go]").first());
    await page.waitForSelector("[data-compare-chart]", { timeout: 30000 });
    await pause(1800);
    await say("The longer storm costs $176,545 more and cancels 7 more flights", 600);
    await zoom(page, page.locator("[data-compare-chart]").first(), 1.3);
    await pause(3800);
    await zoom(page, null);
    await glide(page, 900, 520, 620);
    await pause(2600);
    await say("And shows exactly what was different between the runs", 600);
    const diff = page.locator("[data-compare-settings]").first();
    await diff.evaluate((e) => e.scrollIntoView({ block: "center", behavior: "instant" }));
    await pause(600);
    await zoom(page, diff, 1.5);
    await pause(3500);
    await zoom(page, null);

    // ---------------------------------------------------------------- 6. same answer on every engine
    step("engines");
    await go("/decisioniq");
    const search = page.locator("input[type=search]").first();
    await click(page, search);
    await search.pressSequentially("Florida hurricane", { delay: 45 });
    await pause(1500);
    await say("The same scenario on four engines (BigQuery pushdown, Spark, Trino, DuckDB) finds the same plan", 600);
    const list = page.locator("[data-scenario-list], [data-list], main [role=table], main ul").first();
    await zoom(page, (await list.count()) ? list : page.locator("main").first(), 1.25);
    await pause(4500);
    await zoom(page, null);

    // ---------------------------------------------------------------- 7. publish
    step("publish");
    await go(BASE_SCENARIO);
    await click(page, button("Publish"));
    await pause(1800);
    await say("Publish the plan where people work: back to the source, through an Iceberg engine, or to WorkIQ", 1500);
    await click(page, page.getByText("Local Spark", { exact: true }).first());
    await pause(1800);
    await click(page, page.getByRole("button", { name: /^Publish \d+ rows/ }).first());
    await say("⏩ Spark writes the plan as an Iceberg table through the BigLake catalog (sped up)");
    await fast(4, () => page.waitForFunction(() => !document.querySelector("dialog[open], [role=dialog]") || /Published/.test(document.body.textContent || ""), null, { timeout: 240000, polling: 500 }));
    await pause(1500);
    await say("Published: 217 flight decisions, with the run and who published it", 3500);

    // ---------------------------------------------------------------- 8. act
    step("act");
    await openOntology();
    await click(page, button(/^Actions/));
    await pause(2000);
    await say("Act: approve a proposed grounding; it is written to the source and can be undone", 800);
    const pending = page.locator("li[data-run][data-status=pending]").first();
    await zoom(page, pending, 1.4);
    await pause(2600);
    await zoom(page, null);
    await click(page, pending.getByRole("button", { name: "Approve" }));
    await say("⏩ Writing the change to the aircraft table in BigQuery (sped up)");
    await fast(4, () => page.waitForSelector("li[data-run][data-status=applied]", { timeout: 120000 }).catch(() => {}));
    await pause(800);
    await say("Applied: Active → Maintenance, who approved it, and an Undo button", 600);
    const applied = page.locator("li[data-run][data-status=applied]").first();
    if (await applied.count()) { await zoom(page, applied, 1.4); await pause(3800); await zoom(page, null); }
    await say("From signal to decision to action, on one certified data product", 3500);
} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await page.screenshot({ path: `${out}/failed.png` }).catch(() => {});
}
await say("");
fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
console.log("video", await finish(process.env.FFMPEG));
await ctx.close().catch(() => {});
await browser.close();
process.exit(0);
