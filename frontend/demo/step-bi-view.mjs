// open a saved PulseBI board and capture every tab, scrolled (screenshots, no video)
import { open, click } from "./harness.mjs";
const [tok, out, url] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, page } = await open({ base: BASE, tokenFile: tok, width: 1440, height: 810 });
const shot = (n) => page.screenshot({ path: `${out}/v-${n}.png` });
await page.goto(url, { waitUntil: "domcontentloaded" });
await page.waitForTimeout(9000);
const tabs = await page.evaluate(() => [...document.querySelectorAll("button, [role=tab], a")].filter((b) => b.offsetParent && b.getBoundingClientRect().top < 260 && b.getBoundingClientRect().left > 300).map((b) => b.textContent.trim().replace(/\s*\d+$/, "")).filter((t) => t && t.length < 40 && !/Add page|Widget|Save|Edit|Share|Present|Export|PulseIQ|WorkIQ|CollabIQ|PulseBI|Products|Explorer|DecisionIQ/.test(t)));
console.log("tabs:", tabs.join(" | "));
for (const name of (process.env.TABS ? process.env.TABS.split(",") : tabs)) {
  await click(page, page.getByText(name, { exact: true }).first()).catch(() => {});
  await page.waitForTimeout(9000);
  const f = name.replace(/\W+/g, "_");
  await page.evaluate(() => { const el = [...document.querySelectorAll("*")].filter((e) => e.scrollHeight > e.clientHeight + 200 && /auto|scroll/.test(getComputedStyle(e).overflowY)).sort((a, b) => b.clientWidth - a.clientWidth)[0]; if (el) el.setAttribute("data-demo-board", ""); });
  const h = await page.evaluate(() => document.querySelector("[data-demo-board]")?.scrollHeight || 0);
  for (let y = 0, k = 0; y < h && k < 6; y += 700, k++) {
    await page.evaluate((y) => document.querySelector("[data-demo-board]")?.scrollTo(0, y), y);
    await page.waitForTimeout(3000);
    await shot(`${f}-${k}`);
  }
  const titles = await page.evaluate(() => [...document.querySelectorAll("h2, h3, [data-widget-title], .widget-title")].filter((e) => e.offsetParent).map((e) => e.textContent.trim()).filter((t) => t.length < 80));
  console.log("tab", name, "| height", h, "|", titles.slice(0, 14).join(" · "));
}
await browser.close(); process.exit(0);
