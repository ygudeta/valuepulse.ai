// refine a saved board by prompt (screenshots, no video)
import { open, click } from "./harness.mjs";
const [tok, out, url] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, page } = await open({ base: BASE, tokenFile: tok, width: 1440, height: 810 });
const shot = (n) => page.screenshot({ path: `${out}/r-${n}.png` });
const labels = async () => [...new Set(await page.evaluate(() => [...document.querySelectorAll("button, a, [role=menuitem]")].filter((b) => b.offsetParent && b.textContent.trim()).map((b) => (b.title ? `[${b.title}] ` : "") + b.textContent.trim().replace(/\s+/g, " ").slice(0, 40))))];
await page.goto(url, { waitUntil: "domcontentloaded" });
await page.waitForTimeout(9000);
await click(page, page.getByText("Network", { exact: true }).first());
await page.waitForTimeout(5000);
const dots = await page.evaluate(() => { const b = [...document.querySelectorAll("button")].filter((x) => x.offsetParent && !x.textContent.trim() && x.getBoundingClientRect().top < 90 && x.getBoundingClientRect().left > 1300).pop(); const r = b?.getBoundingClientRect(); return r ? [r.x + r.width / 2, r.y + r.height / 2] : null; });
console.log("dots at", dots);
if (dots) { await page.mouse.move(dots[0], dots[1]); await page.mouse.down(); await page.mouse.up(); }
await page.waitForTimeout(2500);
await shot("0-menu");
console.log("labels:", (await labels()).slice(-30).join(" | "));
console.log("edit els:", await page.evaluate(() => [...document.querySelectorAll("*")].filter((e) => e.textContent.trim() == "Edit" && e.offsetParent).map((e) => e.tagName + "." + (e.className || "").toString().slice(0, 30) + "@" + Math.round(e.getBoundingClientRect().x) + "," + Math.round(e.getBoundingClientRect().y)).join(" | ")));
const ed = await page.evaluate(() => { const e = [...document.querySelectorAll("*")].filter((e) => e.textContent.trim() == "Edit" && e.offsetParent).pop(); const r = e?.getBoundingClientRect(); return r ? [r.x + r.width / 2, r.y + r.height / 2] : null; });
await page.mouse.move(ed[0], ed[1]); await page.mouse.down(); await page.mouse.up();
await page.waitForTimeout(6000);
await click(page, page.getByText("Network", { exact: true }).first()).catch(() => {});
await page.waitForTimeout(3000);
await shot("1-edit");
const box = page.getByPlaceholder(/Describe the dashboard|Ask|change/i).first();
await click(page, box);
await box.fill(process.env.ASK || "Replace the Route Network Map with a map of the 50 busiest routes, drawn as arcs from origin to destination airport and coloured by average arrival delay.");
await click(page, page.getByRole("button", { name: /Generate Agentic BI|Update|Apply/ }).first());
const t0 = Date.now();
for (let i = 0; i < 24; i++) {
  await page.waitForTimeout(20000);
  const busy = await page.getByRole("button", { name: /Generate Agentic BI/ }).first().isDisabled().catch(() => "?");
  console.log(((Date.now() - t0) / 1000).toFixed(0) + "s busy:", busy);
  if (i > 0 && busy === false) break;
}
await shot("2-refined");
await page.evaluate(() => { const t = [...document.querySelectorAll("*")].filter((e) => e.children.length < 3 && /Route Network Map|Busiest Routes|Route Map|Delay Map|Routes:/i.test(e.textContent || "") && e.getBoundingClientRect().height < 60 && e.getBoundingClientRect().top > 120).pop(); t?.scrollIntoView({ block: "start" }); });
await page.waitForTimeout(4000);
await shot("3-route");
await page.mouse.wheel(0, 500); await page.waitForTimeout(3000); await shot("4-route-below");
await browser.close(); process.exit(0);
