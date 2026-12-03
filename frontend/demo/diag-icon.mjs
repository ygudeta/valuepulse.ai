import { open } from "./harness.mjs";
const [tokFile, question] = process.argv.slice(2);
const { browser, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tokFile });
await page.goto("https://azure.valuepulse.ai/", { waitUntil: "load" });
await page.waitForTimeout(4000);
const box = page.locator("textarea").first();
await box.click(); await box.fill(question); await page.keyboard.press("Enter");
for (let i = 0; i < 50; i++) { await page.waitForTimeout(2000); if (await page.$("[data-onto-node]")) break; }
await page.waitForTimeout(1500);
console.log(JSON.stringify(await page.$$eval("[data-onto-icon]", (es) => es.slice(0, 3).map((e) => {
  const cs = getComputedStyle(e);
  return { ns: e.namespaceURI, cls: e.getAttribute("class"), w: e.getBoundingClientRect().width, mask: (cs.maskImage || cs.webkitMaskImage || "").slice(0, 60), bg: cs.backgroundColor, display: cs.display };
})), null, 1));
console.log("foreignObject count", await page.$$eval("foreignObject", (f) => f.length));
await browser.close();
