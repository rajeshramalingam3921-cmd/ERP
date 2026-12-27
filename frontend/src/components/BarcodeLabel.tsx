"use client";
import { useState } from "react";
import { Button, Field, Modal } from "@/components/ui";
import { useT } from "@/lib/i18n";

/**
 * Standard ISO/IEC 15417 Code-128 bar/space module patterns (codes 0..106).
 * Code Set B covers ASCII 32..126 (all standard SKUs, bin codes, batch numbers, serials).
 */
const CODE128_PATTERNS: readonly string[] = [
  "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
  "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
  "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
  "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
  "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
  "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
  "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
  "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
  "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
  "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
  "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
];

const START_B = 104;
const STOP = 106;

/** Encodes a string into Code-128B bars as { x, w } rects plus total module width (including quiet zones). */
export function encodeCode128B(raw: string): { bars: { x: number; w: number }[]; width: number } {
  const clean = Array.from(raw.trim()).filter((ch) => {
    const c = ch.charCodeAt(0);
    return c >= 32 && c <= 126;
  });
  const codes: number[] = [START_B];
  let checksum = START_B;
  clean.forEach((ch, idx) => {
    const val = ch.charCodeAt(0) - 32;
    codes.push(val);
    checksum += val * (idx + 1);
  });
  codes.push(checksum % 103);
  codes.push(STOP);

  const quiet = 10;
  let x = quiet;
  const bars: { x: number; w: number }[] = [];
  for (const code of codes) {
    const pattern = CODE128_PATTERNS[code];
    for (let i = 0; i < pattern.length; i++) {
      const w = Number(pattern[i]);
      if (i % 2 === 0) bars.push({ x, w });
      x += w;
    }
  }
  return { bars, width: x + quiet };
}

export function Code128Svg({ value, height = 44 }: { value: string; height?: number }) {
  const { bars, width } = encodeCode128B(value);
  return (
    <svg
      role="img"
      aria-label={`Code 128 barcode ${value}`}
      viewBox={`0 0 ${width} ${height}`}
      style={{ width: "100%", maxWidth: 260, height, display: "block", background: "#fff" }}
      preserveAspectRatio="none"
    >
      <rect x={0} y={0} width={width} height={height} fill="#ffffff" />
      {bars.map((b, i) => (
        <rect key={i} x={b.x} y={0} width={b.w} height={height} fill="#0f172a" />
      ))}
    </svg>
  );
}

export type BarcodeLabelItem = {
  code: string;
  title: string;
  subtitle?: string;
  footer?: string;
};

function escHtml(s: string): string {
  return s.replaceAll("&", "&amp;").replaceAll("<", "&lt;").replaceAll(">", "&gt;").replaceAll("\"", "&quot;");
}

function renderSvgMarkup(value: string, height = 42): string {
  const { bars, width } = encodeCode128B(value);
  const rects = bars.map((b) => `<rect x="${b.x}" y="0" width="${b.w}" height="${height}" fill="#0f172a"/>`).join("");
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${width} ${height}" width="100%" height="${height}" preserveAspectRatio="none"><rect x="0" y="0" width="${width}" height="${height}" fill="#ffffff"/>${rects}</svg>`;
}

export function BarcodePrintModal({
  open,
  onClose,
  title,
  labels,
  companyName,
}: {
  open: boolean;
  onClose: () => void;
  title: string;
  labels: BarcodeLabelItem[];
  companyName?: string;
}) {
  const tl = useT();
  const [copies, setCopies] = useState("1");
  const [size, setSize] = useState<"50x25" | "70x35" | "a4">("70x35");

  const copyCount = Math.min(50, Math.max(1, Math.floor(Number(copies) || 1)));

  const handlePrint = () => {
    const win = window.open("", "_blank", "width=880,height=700");
    if (!win) return;
    const expanded: BarcodeLabelItem[] = [];
    for (const l of labels) {
      for (let i = 0; i < copyCount; i++) expanded.push(l);
    }
    const cardCss =
      size === "50x25"
        ? "width:50mm;min-height:25mm;padding:2mm;font-size:9px;"
        : size === "70x35"
          ? "width:70mm;min-height:35mm;padding:3mm;font-size:10.5px;"
          : "width:63mm;min-height:36mm;padding:3mm;font-size:10.5px;";
    const cards = expanded
      .map(
        (l) => `<div class="lbl">
          ${companyName ? `<div class="co">${escHtml(companyName)}</div>` : ""}
          <div class="t">${escHtml(l.title)}</div>
          ${l.subtitle ? `<div class="s">${escHtml(l.subtitle)}</div>` : ""}
          <div class="bc">${renderSvgMarkup(l.code, size === "50x25" ? 28 : 38)}</div>
          <div class="code">${escHtml(l.code)}</div>
          ${l.footer ? `<div class="f">${escHtml(l.footer)}</div>` : ""}
        </div>`,
      )
      .join("");
    win.document.write(`<!doctype html><html><head><title>${escHtml(title)}</title><style>
      *{box-sizing:border-box;font-family:system-ui,-apple-system,sans-serif}
      body{margin:8mm;background:#fff;color:#0f172a}
      .sheet{display:flex;flex-wrap:wrap;gap:3mm}
      .lbl{${cardCss}border:1px solid #cbd5e1;border-radius:2mm;break-inside:avoid;display:flex;flex-direction:column;justify-content:space-between;background:#fff}
      .co{font-size:0.75em;text-transform:uppercase;letter-spacing:.06em;color:#475569}
      .t{font-weight:700;line-height:1.2;margin-top:1px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
      .s{font-size:0.85em;color:#475569;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
      .bc{margin:2mm 0 1mm}
      .code{font-family:ui-monospace,SFMono-Regular,monospace;font-weight:700;text-align:center;letter-spacing:.08em}
      .f{font-size:0.8em;color:#334155;text-align:center;margin-top:1px}
      @media print{body{margin:4mm}.lbl{border-color:#94a3b8}}
    </style></head><body><div class="sheet">${cards}</div><script>window.onload=function(){window.print();}</script></body></html>`);
    win.document.close();
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      title={title}
      size="lg"
      footer={
        <>
          <Button onClick={onClose}>{tl("Close")}</Button>
          <Button variant="primary" onClick={handlePrint} disabled={labels.length === 0}>
            {tl("Print {n} label(s)", { n: labels.length * copyCount })}
          </Button>
        </>
      }
    >
      <div className="stack">
        <div className="grid grid-2">
          <Field label="Label size">
            <select value={size} onChange={(e) => setSize(e.target.value as "50x25" | "70x35" | "a4")}>
              <option value="50x25">{tl("Thermal 50 × 25 mm")}</option>
              <option value="70x35">{tl("Thermal 70 × 35 mm")}</option>
              <option value="a4">{tl("A4 sticker sheet (3 × 8)")}</option>
            </select>
          </Field>
          <Field label="Copies per label">
            <input type="number" min={1} max={50} value={copies} onChange={(e) => setCopies(e.target.value)} />
          </Field>
        </div>
        <div className="grid grid-2" style={{ maxHeight: 420, overflowY: "auto" }}>
          {labels.slice(0, 24).map((l, idx) => (
            <div
              key={`${l.code}-${idx}`}
              className="card"
              style={{ padding: "0.75rem", background: "#fff", border: "1px solid var(--border)" }}
            >
              {companyName && <div className="muted small" style={{ textTransform: "uppercase", letterSpacing: "0.05em" }}>{companyName}</div>}
              <div style={{ fontWeight: 600, marginBottom: 2 }}>{l.title}</div>
              {l.subtitle && <div className="muted small" style={{ marginBottom: 6 }}>{l.subtitle}</div>}
              <Code128Svg value={l.code} height={40} />
              <div className="mono small" style={{ textAlign: "center", fontWeight: 600, marginTop: 4 }}>{l.code}</div>
              {l.footer && <div className="muted small" style={{ textAlign: "center", marginTop: 2 }}>{l.footer}</div>}
            </div>
          ))}
        </div>
        {labels.length > 24 && (
          <div className="muted small">{tl("Showing first 24 labels in preview; all {n} labels will print.", { n: labels.length })}</div>
        )}
      </div>
    </Modal>
  );
}
