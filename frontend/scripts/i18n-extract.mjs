// Collects the English source texts that the web app translates and writes src/locales/_keys.json.
// Sources: the menu catalogue (lib/modules.ts), status labels (lib/format.ts), every literal passed to t("…") / tt("…") / tl("…") / say("…"),
// and, for the files listed in scripts/i18n-scope.json, the texts the shared components translate themselves (PageHeader title and
// subtitle, Field label and hint, Empty / Modal title, Loading label, Tabs labels) and the words passed to the shared cancel and
// reason dialogs. The same file names the label maps to collect (_labels), the constants made of texts (_texts) and the fixed texts
// the API sends (_server).
// Run: node scripts/i18n-extract.mjs   (then add the new texts to each src/locales/<code>.json)
import { readFileSync, readdirSync, statSync, writeFileSync } from "node:fs";
import { join } from "node:path";

const root = new URL("../src/", import.meta.url).pathname;
const keys = new Set();
const add = (k) => { const v = k.trim(); if (/[A-Za-z]{2,}/.test(v) || /\p{L}/u.test(v) && v.length > 1) keys.add(v); };
const unescape = (s) => s.replace(/\\"/g, '"').replace(/\\\\/g, "\\");

const modules = readFileSync(join(root, "lib/modules.ts"), "utf8");
const catalogue = modules.slice(modules.indexOf("export const MODULES"), modules.indexOf("export function allowed"));
for (const m of catalogue.matchAll(/\b(name|summary|label|note): "((?:[^"\\]|\\.)+)"/g)) add(unescape(m[2]));
for (const m of catalogue.matchAll(/sec\("[\d.]*", "((?:[^"\\]|\\.)+)"/g)) add(unescape(m[1]));

const format = readFileSync(join(root, "lib/format.ts"), "utf8");
const status = format.slice(format.indexOf("export const STATUS_LABEL"), format.indexOf("};", format.indexOf("export const STATUS_LABEL")));
for (const m of status.matchAll(/: "((?:[^"\\]|\\.)+)"/g)) add(unescape(m[1]));

const walk = (dir) => readdirSync(dir).flatMap((f) => {
  const p = join(dir, f);
  return statSync(p).isDirectory() ? (f === "locales" ? [] : walk(p)) : /\.(tsx?|mjs)$/.test(f) ? [p] : [];
});
const lit = String.raw`"((?:[^"\\]|\\.)+)"`;
for (const file of walk(root)) {
  const src = readFileSync(file, "utf8");
  for (const m of src.matchAll(new RegExp(String.raw`\b(?:t[tl]?|say)\(\s*` + lit, "g"))) add(unescape(m[1]));
  for (const m of src.matchAll(new RegExp(String.raw`\bt[tl]?\([^()"]*\?\s*` + lit + String.raw`\s*:\s*` + lit + String.raw`\s*[,)]`, "g"))) { add(unescape(m[1])); add(unescape(m[2])); }
}
const scope = JSON.parse(readFileSync(new URL("./i18n-scope.json", import.meta.url), "utf8"));
const app = new URL("../", import.meta.url).pathname;
for (const [area, files] of Object.entries(scope)) {
  if (area.startsWith("_")) continue;
  for (const f of files) {
    const src = readFileSync(join(app, f), "utf8");
    for (const m of src.matchAll(new RegExp(String.raw`<(PageHeader|Field|Empty|Modal|Loading)\b[^>]*?>`, "gs"))) {
      for (const a of m[0].matchAll(new RegExp(String.raw`\b(title|subtitle|label|hint)=` + lit, "g"))) add(unescape(a[2]));
    }
    for (const m of src.matchAll(new RegExp(String.raw`\b(?:what|action)=` + lit, "g"))) add(unescape(m[1]));
    for (const m of src.matchAll(new RegExp(String.raw`\bid:\s*"[^"]*",\s*label:\s*` + lit, "g"))) add(unescape(m[1]));
    for (const m of src.matchAll(new RegExp(String.raw`\blabel:\s*` + lit + String.raw`,\s*sub:\s*` + lit, "g"))) { add(unescape(m[1])); add(unescape(m[2])); }
  }
}
// From "const NAME … =" to the line that ends the constant.
const constant = (f, name) => {
  const body = new RegExp(String.raw`\bconst ${name}\b[^=]*=\s*([\s\S]*?[\]}])(?: as const)?;\r?\n`).exec(readFileSync(join(app, f), "utf8"))?.[1];
  if (!body) throw new Error(`${f}: constant ${name} not found`);
  return body;
};
for (const [f, names] of Object.entries(scope._labels)) {
  for (const name of names) {
    // String values follow ":" in a map, or stand alone in a list.
    const body = constant(f, name);
    const values = body.startsWith("[") && !body.includes("{") ? body.matchAll(new RegExp(lit, "g")) : body.matchAll(new RegExp(String.raw`(?<!\b(?:tone|id|path|key|perm|href|keywords|shortcut)): ` + lit, "g"));
    for (const m of values) add(unescape(m[1]));
  }
}
// Constants in which every text is shown, wherever it stands (all but the ids).
for (const [f, names] of Object.entries(scope._texts)) for (const name of names) for (const m of constant(f, name).matchAll(new RegExp(String.raw`(\bid: )?` + lit, "g"))) if (!m[1]) add(unescape(m[2]));
Object.values(scope._server).flat().forEach(add);
// Fixed texts used by shared components.
["Loading…", "View all", "Download PDF", "Reject", "Income", "Expenses", "Net", "Monthly income and expenses", "Customer", "Supplier", "Close", "Planned", "Live", "Partial", "No access", "Language", "Company default",
  "Could not reach the server.", "Too many requests. Please wait a moment and try again."].forEach(add);

const sorted = [...keys].sort((a, b) => a.localeCompare(b, "en"));
writeFileSync(join(root, "locales/_keys.json"), JSON.stringify(sorted, null, 1) + "\n");
console.log(`${sorted.length} texts`);
