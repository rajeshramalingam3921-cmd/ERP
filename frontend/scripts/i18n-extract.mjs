// Collects the English source texts that the web app translates and writes src/locales/_keys.json.
// Sources: the menu catalogue (lib/modules.ts), status labels (lib/format.ts) and every literal passed to t("…") / tt("…").
// Run: node scripts/i18n-extract.mjs   (then add the new texts to each src/locales/<code>.json)
import { readFileSync, readdirSync, statSync, writeFileSync } from "node:fs";
import { join } from "node:path";

const root = new URL("../src/", import.meta.url).pathname;
const keys = new Set();
const unescape = (s) => s.replace(/\\"/g, '"').replace(/\\\\/g, "\\");

const modules = readFileSync(join(root, "lib/modules.ts"), "utf8");
const catalogue = modules.slice(modules.indexOf("export const MODULES"), modules.indexOf("export function allowed"));
for (const m of catalogue.matchAll(/\b(name|summary|label|note): "((?:[^"\\]|\\.)+)"/g)) keys.add(unescape(m[2]));
for (const m of catalogue.matchAll(/sec\("[\d.]*", "((?:[^"\\]|\\.)+)"/g)) keys.add(unescape(m[1]));

const format = readFileSync(join(root, "lib/format.ts"), "utf8");
const status = format.slice(format.indexOf("export const STATUS_LABEL"), format.indexOf("};", format.indexOf("export const STATUS_LABEL")));
for (const m of status.matchAll(/: "((?:[^"\\]|\\.)+)"/g)) keys.add(unescape(m[1]));

const walk = (dir) => readdirSync(dir).flatMap((f) => {
  const p = join(dir, f);
  return statSync(p).isDirectory() ? (f === "locales" ? [] : walk(p)) : /\.(tsx?|mjs)$/.test(f) ? [p] : [];
});
const lit = String.raw`"((?:[^"\\]|\\.)+)"`;
for (const file of walk(root)) {
  const src = readFileSync(file, "utf8");
  for (const m of src.matchAll(new RegExp(String.raw`\bt{1,2}\(\s*` + lit, "g"))) keys.add(unescape(m[1]));
  for (const m of src.matchAll(new RegExp(String.raw`\bt{1,2}\([^()"]*\?\s*` + lit + String.raw`\s*:\s*` + lit + String.raw`\s*[,)]`, "g"))) { keys.add(unescape(m[1])); keys.add(unescape(m[2])); }
}
// Fixed texts used by shared components.
["Loading…", "Close", "Planned", "Live", "Partial", "No access", "Language", "Company default"].forEach((k) => keys.add(k));

const sorted = [...keys].sort((a, b) => a.localeCompare(b, "en"));
writeFileSync(join(root, "locales/_keys.json"), JSON.stringify(sorted, null, 1) + "\n");
console.log(`${sorted.length} texts`);
