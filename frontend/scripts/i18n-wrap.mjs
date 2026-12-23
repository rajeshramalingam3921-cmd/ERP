// Wraps the visible English text of page files in tl("…") so it is translated, using the TypeScript syntax tree.
// Run: node scripts/i18n-wrap.mjs <file.tsx>…   then: node scripts/i18n-extract.mjs, and add the new texts to each catalogue.
// What it wraps:
//   - text between JSX tags (headings, table headers, options, links, paragraphs), except inside <code>, <pre>, <kbd>, and strings
//     shown as JSX children, also as a branch of ?:, &&, || or ??;
//   - placeholder / title / aria-label / alt on HTML elements, and title / subtitle / label / hint / placeholder on page-local
//     components. The shared components (PageHeader, Field, Empty, Modal, Loading) translate those props themselves, so they are
//     left alone; i18n-extract.mjs collects them for the files listed in i18n-scope.json.
// Each component that gets wrapped text receives `const tl = useT();` as its first statement (a hook, so only in PascalCase
// components). Text in a lower-case helper function is not changed and is reported, to be handled by hand.
import { readFileSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
const ts = createRequire(import.meta.url)("typescript");

const SELF = { PageHeader: ["title", "subtitle"], Field: ["label", "hint"], Empty: ["title"], Modal: ["title"], Loading: ["label"] };
const NATIVE_ATTRS = ["placeholder", "title", "aria-label", "alt"];
const COMPONENT_ATTRS = ["title", "subtitle", "label", "hint", "placeholder", "linkLabel", "note", "ariaLabel"];
const SKIP_TAGS = ["code", "pre", "kbd"];
const ENTITIES = { "&amp;": "&", "&lt;": "<", "&gt;": ">", "&quot;": '"', "&apos;": "'", "&nbsp;": " ", "&rsquo;": "’", "&lsquo;": "‘", "&ldquo;": "“", "&rdquo;": "”", "&mdash;": "—", "&ndash;": "–", "&hellip;": "…", "&times;": "×", "&rarr;": "→", "&larr;": "←" };
const decode = (s) => s.replace(/&[a-z]+;/g, (e) => ENTITIES[e] ?? e).replace(/&#(\d+);/g, (_, n) => String.fromCodePoint(+n));
const worthy = (s) => /[A-Za-z]{2,}/.test(decode(s));
const lit = (s) => JSON.stringify(s);

const tagName = (el) => (el && (ts.isJsxOpeningElement(el) || ts.isJsxSelfClosingElement(el)) ? el.tagName.getText() : "");
const isPascal = (n) => /^[A-Z]/.test(n);

function componentOf(node) {
  for (let p = node.parent; p; p = p.parent) {
    if (ts.isFunctionDeclaration(p) && p.name && isPascal(p.name.text)) return p;
    if ((ts.isArrowFunction(p) || ts.isFunctionExpression(p)) && ts.isVariableDeclaration(p.parent) && isPascal(p.parent.name.getText())) return p;
  }
  return null;
}

function shownAsChild(node) {
  let n = node;
  for (let p = n.parent; p; n = p, p = p.parent) {
    if (ts.isParenthesizedExpression(p)) continue;
    if (ts.isConditionalExpression(p) && (p.whenTrue === n || p.whenFalse === n)) continue;
    if (ts.isBinaryExpression(p) && p.right === n && [ts.SyntaxKind.AmpersandAmpersandToken, ts.SyntaxKind.BarBarToken, ts.SyntaxKind.QuestionQuestionToken].includes(p.operatorToken.kind)) continue;
    return ts.isJsxExpression(p) && (ts.isJsxElement(p.parent) || ts.isJsxFragment(p.parent));
  }
  return false;
}

let total = 0;
for (const file of process.argv.slice(2)) {
  const src = readFileSync(file, "utf8");
  const sf = ts.createSourceFile(file, src, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX);
  const edits = [];
  const comps = new Set();
  const skipped = [];

  const want = (node) => {
    const c = componentOf(node);
    if (!c || !c.body || !ts.isBlock(c.body)) { skipped.push(sf.getLineAndCharacterOfPosition(node.getStart()).line + 1); return false; }
    comps.add(c);
    return true;
  };

  const visit = (node) => {
    if (ts.isJsxText(node) && worthy(node.text)) {
      const parentTag = ts.isJsxElement(node.parent) ? tagName(node.parent.openingElement) : "";
      if (!SKIP_TAGS.includes(parentTag) && want(node)) {
        const raw = node.text;
        const lead = /^\s*/.exec(raw)[0], trail = /\s*$/.exec(raw)[0];
        const text = decode(raw.trim().replace(/\s*\n\s*/g, " "));
        // <option>Text</option> submits its text as the value, so the English text is kept as an explicit value.
        if (parentTag === "option" && !node.parent.openingElement.attributes.properties.some((a) => ts.isJsxAttribute(a) && a.name.getText() === "value")) {
          const end = node.parent.openingElement.tagName.getEnd();
          edits.push([end, end, ` value=${lit(text)}`]);
        }
        const sig = (w) => (w && !w.includes("\n") ? '{" "}' : w);
        // getFullStart, not getStart: getStart skips the leading space, which would then be written twice.
        edits.push([node.getFullStart(), node.getEnd(), sig(lead) + `{tl(${lit(text)})}` + sig(trail)]);
      }
    }
    if (ts.isJsxAttribute(node) && node.initializer && ts.isStringLiteral(node.initializer) && worthy(node.initializer.text)) {
      const tag = tagName(node.parent.parent);
      const name = node.name.getText();
      const wrap = isPascal(tag) ? COMPONENT_ATTRS.includes(name) && !(SELF[tag] ?? []).includes(name) : NATIVE_ATTRS.includes(name);
      if (wrap && want(node)) edits.push([node.initializer.getStart(), node.initializer.getEnd(), `{tl(${lit(node.initializer.text)})}`]);
    }
    // A string shown as a JSX child, directly or as a branch of ?:, &&, || or ?? — e.g. {open ? "Close" : "Open"}.
    if (ts.isStringLiteral(node) && worthy(node.text) && shownAsChild(node) && want(node)) {
      edits.push([node.getStart(), node.getEnd(), `tl(${lit(node.text)})`]);
    }
    ts.forEachChild(node, visit);
  };
  visit(sf);
  if (!edits.length) { if (skipped.length) console.log(`${file}: not changed; text outside a component at lines ${skipped.join(", ")}`); continue; }

  for (const c of comps) {
    if (!/\bconst tl = useT\(\);/.test(c.body.getText())) edits.push([c.body.getStart() + 1, c.body.getStart() + 1, "\n  const tl = useT();"]);
  }
  let out = src;
  for (const [s, e, r] of edits.sort((a, b) => b[0] - a[0])) out = out.slice(0, s) + r + out.slice(e);

  if (!/import\s*{[^}]*\buseT\b[^}]*}\s*from\s*"@\/lib\/i18n"/.test(out)) {
    const existing = /import\s*{([^}]*)}\s*from\s*"@\/lib\/i18n";/.exec(out);
    if (existing) out = out.replace(existing[0], `import {${existing[1].trimEnd()}, useT } from "@/lib/i18n";`);
    else {
      const imports = [...out.matchAll(/^import [^;]+;$/gm)];
      const at = imports.length ? imports.at(-1).index + imports.at(-1)[0].length : (out.startsWith('"use client"') ? out.indexOf("\n") + 1 : 0);
      out = out.slice(0, at) + `\nimport { useT } from "@/lib/i18n";` + out.slice(at);
    }
  }
  writeFileSync(file, out);
  total += edits.length;
  console.log(`${file}: ${edits.length} changes${skipped.length ? `; text outside a component at lines ${skipped.join(", ")}` : ""}`);
}
console.log(`total ${total}`);
