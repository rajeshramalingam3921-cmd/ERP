// Wraps the visible English text of page files in tl("…") so it is translated, using the TypeScript syntax tree.
// Run: node scripts/i18n-wrap.mjs <file.tsx>…   then: node scripts/i18n-extract.mjs, and add the new texts to each catalogue.
// What it wraps:
//   - text between JSX tags (headings, table headers, options, links, paragraphs), except inside <code>, <pre>, <kbd>, and strings
//     shown as JSX children, also as a branch of ?:, &&, || or ??;
//   - placeholder / title / aria-label / alt on HTML elements, and title / subtitle / label / hint / placeholder on page-local
//     components. The shared components (PageHeader, Field, Empty, Modal, Loading) translate those props themselves, so they are
//     left alone; i18n-extract.mjs collects them for the files listed in i18n-scope.json;
//   - the same props given as `cond ? "A" : "B"`, and whole sentences held as strings (form errors and "done" messages);
//   - `text ${value}` templates, as tl("text {value}", { value }). Class names, links, keys and API paths are left alone. A
//     template whose values contain text of their own is reported, to be handled by hand.
// Each component that gets wrapped text receives `const tl = useT();` as its first statement (a hook, so only in PascalCase
// components). Text in a lower-case helper function is not changed and is reported, to be handled by hand.
// Text split around a value ("Bill" … "settled via" …) reads wrongly in other languages: join it by hand into one sentence with
// {placeholders}, using rich() from lib/i18n when a value is a link or bold text.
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

/** The name of the JSX attribute a node is the value of (directly, or as a branch of ?:, && or ??), or "". */
function attrOf(node) {
  let n = node;
  for (let p = n.parent; p; n = p, p = p.parent) {
    if (ts.isParenthesizedExpression(p) || (ts.isConditionalExpression(p) && p.condition !== n) || (ts.isBinaryExpression(p) && p.right === n && p.operatorToken.kind !== ts.SyntaxKind.EqualsEqualsEqualsToken)) continue;
    if (ts.isJsxExpression(p)) { n = p; p = p.parent; }
    return ts.isJsxAttribute(p) ? { name: p.name.getText(), tag: tagName(p.parent.parent), literal: n === node } : null;
  }
  return null;
}
const inTl = (node) => { for (let p = node.parent; p; p = p.parent) if (ts.isCallExpression(p) && /^(tl?|tt)$/.test(p.expression.getText()) && p.arguments[0] && p.arguments[0].getStart() <= node.getStart() && node.getEnd() <= p.arguments[0].getEnd()) return true; return false; };
const compared = (node) => ts.isBinaryExpression(node.parent) && /^[!=]==?$/.test(node.parent.operatorToken.getText());
const CODE_ATTRS = /^(className|href|key|id|src|style|htmlFor|name|value|type|path|to|d|points|transform|viewBox)$/;

function placeholder(e) {
  while (ts.isParenthesizedExpression(e) || ts.isNonNullExpression(e)) e = e.expression;
  if (ts.isBinaryExpression(e) && e.operatorToken.kind === ts.SyntaxKind.QuestionQuestionToken) return placeholder(e.left);
  if (/^i \+ 1$/.test(e.getText()) || /\blineNo$/.test(e.getText())) return "n";
  if (ts.isCallExpression(e) && e.arguments.length && ts.isIdentifier(e.expression)) return placeholder(e.arguments[0]);
  if (ts.isPropertyAccessExpression(e)) return e.name.text;
  if (ts.isIdentifier(e)) return e.text;
  return "value";
}

let total = 0;
for (const file of process.argv.slice(2)) {
  const src = readFileSync(file, "utf8");
  const sf = ts.createSourceFile(file, src, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX);
  const edits = [];
  const comps = new Set();
  const skipped = [];
  const byHand = [];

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
    // The same props as above, given as a condition; and whole sentences held as strings.
    if (ts.isStringLiteral(node) && worthy(node.text) && !inTl(node) && !compared(node)) {
      const a = attrOf(node);
      const shown = a && !a.literal && (NATIVE_ATTRS.includes(a.name) || COMPONENT_ATTRS.includes(a.name) || a.name === "action" || a.name === "what");
      const sentence = !a && /^[A-Z].* .*[.?]$/.test(node.text) && !ts.isImportDeclaration(node.parent) && !shownAsChild(node);
      if ((shown || sentence) && want(node)) edits.push([node.getStart(), node.getEnd(), `tl(${lit(node.text)})`]);
    }
    if (ts.isTemplateExpression(node) && !inTl(node)) {
      const fixed = node.head.text + node.templateSpans.map((x) => ` ${x.literal.text}`).join("");
      const a = attrOf(node);
      const text = /[A-Za-z]{2,}/.test(fixed) && /[A-Za-z]{2,}:? | [A-Za-z]{2,}/.test(node.head.text + node.templateSpans.map((x) => "\0" + x.literal.text).join(""));
      if (text && !/^[/?]/.test(node.head.text) && !/\/[a-z-]+[/?]?/.test(fixed) && !(a && CODE_ATTRS.test(a.name))) {
        const parts = node.templateSpans.map((x) => x.expression);
        if (parts.some((x) => /["`]/.test(x.getText().replace(/\?\? ""/g, "")))) byHand.push(sf.getLineAndCharacterOfPosition(node.getStart()).line + 1);
        else if (want(node)) {
          const vars = new Map();
          const names = parts.map((x) => {
            const base = placeholder(x), code = x.getText();
            for (let k = 1; ; k++) { const n = k === 1 ? base : base + k; if (!vars.has(n) || vars.get(n) === code) { vars.set(n, code); return n; } }
          });
          const msg = node.head.text + node.templateSpans.map((x, k) => `{${names[k]}}${x.literal.text}`).join("");
          edits.push([node.getStart(), node.getEnd(), `tl(${lit(msg)}, { ${[...vars].map(([n, v]) => (n === v ? n : `${n}: ${v}`)).join(", ")} })`]);
        }
      }
    }
    ts.forEachChild(node, visit);
  };
  visit(sf);
  if (byHand.length) console.log(`${file}: template with text inside its values, by hand: ${byHand.join(", ")}`);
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
