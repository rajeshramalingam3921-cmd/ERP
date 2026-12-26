"use client";
import { useState } from "react";
import { money, moneyCompact, monthShort, qtyCompact, qtyFmt } from "@/lib/format";
import { useT } from "@/lib/i18n";

type Point = { month: string; income: number; expenses: number };
const COLORS = ["var(--series-1)", "var(--series-2)"] as const;

function niceMax(v: number) {
  if (v <= 0) return 1;
  const p = Math.pow(10, Math.floor(Math.log10(v)));
  for (const m of [1, 2, 2.5, 5, 10]) if (m * p >= v) return m * p;
  return 10 * p;
}

/** Width of the widest text on the axis, in the units of the drawing. */
function widest(texts: string[], fontSize: number) {
  const c = typeof document === "undefined" ? null : document.createElement("canvas").getContext("2d");
  if (!c) return 0;
  c.font = `${fontSize}px ${getComputedStyle(document.body).fontFamily}`;
  return Math.max(0, ...texts.map((t) => c.measureText(t).width));
}

/** Grouped bars: two series per month (income vs expenses by default), in rupees or in quantities. Hover or focus a month for exact values; table view for accessibility. */
export function TrendChart({ data, labels = ["Income", "Expenses"], net = "Net", title = "Monthly income and expenses", unit = "money" }:
  { data: Point[]; labels?: [string, string]; net?: string | null; title?: string; unit?: "money" | "quantity" }) {
  const tl = useT();
  const isMoney = unit === "money";
  const plain = isMoney ? money : qtyFmt, axis = isMoney ? moneyCompact : qtyCompact;
  const names = [tl(labels[0]), tl(labels[1])];
  const netName = net && tl(net);
  const SERIES = [{ key: "income", label: names[0], color: COLORS[0] }, { key: "expenses", label: names[1], color: COLORS[1] }] as const;
  const [hover, setHover] = useState<number | null>(null);
  const [asTable, setAsTable] = useState(false);
  const W = 720, H = 240, L = 56, R = 8, T = 10, B = 26;
  const max = niceMax(Math.max(0, ...data.flatMap((d) => [d.income, d.expenses])));
  const min = Math.min(0, ...data.flatMap((d) => [d.income, d.expenses]));
  const lo = min < 0 ? -niceMax(-min) : 0;
  const y = (v: number) => T + (H - T - B) * (1 - (v - lo) / (max - lo));
  const band = (W - L - R) / Math.max(1, data.length);
  const barW = Math.max(4, Math.min(24, (band - 10) / 2));
  // Every second month is named when there are many, or when the names are too long to stand side by side.
  const named = data.length > 12 || widest(data.map((d) => monthShort(d.month)), 11) > band - 4 ? 2 : 1;
  const ticks = [0, 0.25, 0.5, 0.75, 1].map((f) => lo + (max - lo) * f);

  const bar = (x: number, v: number) => {
    const y0 = y(0), y1 = y(v), h = Math.abs(y1 - y0);
    if (h < 0.5) return null;
    const top = Math.min(y0, y1), r = Math.min(4, h, barW / 2);
    // Rounded at the data end only; square at the baseline.
    return v >= 0
      ? `M${x},${y0} V${top + r} Q${x},${top} ${x + r},${top} H${x + barW - r} Q${x + barW},${top} ${x + barW},${top + r} V${y0} Z`
      : `M${x},${y0} V${top + h - r} Q${x},${top + h} ${x + r},${top + h} H${x + barW - r} Q${x + barW},${top + h} ${x + barW},${top + h - r} V${y0} Z`;
  };

  return (
    <div>
      <div className="row gap wrap" style={{ marginBottom: 8 }}>
        <div className="chart-legend" aria-hidden={asTable}>
          {SERIES.map((s) => <span key={s.key}><i style={{ background: s.color }} />{s.label}</span>)}
        </div>
        <div className="spacer" />
        <button className="btn btn-ghost" onClick={() => setAsTable(!asTable)} aria-pressed={asTable}>{asTable ? tl("Show chart") : tl("Show table")}</button>
      </div>
      {asTable ? (
        <div className="table-wrap">
          <table>
            <thead><tr><th>{tl("Month")}</th><th className="num">{names[0]}</th><th className="num">{names[1]}</th>{net && <th className="num">{netName}</th>}</tr></thead>
            <tbody>{data.map((d) => <tr key={d.month}><td>{monthShort(d.month)}</td><td className="num">{plain(d.income)}</td><td className="num">{plain(d.expenses)}</td>{net && <td className="num">{plain(d.income - d.expenses)}</td>}</tr>)}</tbody>
          </table>
        </div>
      ) : (
        <div style={{ position: "relative" }}>
          <svg viewBox={`0 0 ${W} ${H}`} width="100%" role="img" aria-label={tl(title)} style={{ display: "block", overflow: "visible" }}
            onMouseLeave={() => setHover(null)}>
            {ticks.map((t) => (
              <g key={t}>
                <line x1={L} x2={W - R} y1={y(t)} y2={y(t)} stroke="var(--grid)" strokeWidth={1} />
                <text x={L - 8} y={y(t)} dy="0.32em" textAnchor="end" fontSize={11} fill="var(--text-3)" style={{ fontVariantNumeric: "tabular-nums" }}>{axis(t)}</text>
              </g>
            ))}
            {data.map((d, i) => {
              const cx = L + band * i + band / 2;
              const x1 = cx - barW - 1, x2 = cx + 1; // 2px gap between the pair
              return (
                <g key={d.month} tabIndex={0} role="listitem" aria-label={`${monthShort(d.month)}: ${names[0]} ${plain(d.income)}, ${names[1]} ${plain(d.expenses)}`}
                  onMouseEnter={() => setHover(i)} onFocus={() => setHover(i)} onBlur={() => setHover(null)} style={{ outline: "none" }}>
                  <rect x={L + band * i} y={T} width={band} height={H - T - B} fill={hover === i ? "var(--surface-2)" : "transparent"} />
                  {bar(x1, d.income) && <path d={bar(x1, d.income)!} fill={SERIES[0].color} />}
                  {bar(x2, d.expenses) && <path d={bar(x2, d.expenses)!} fill={SERIES[1].color} />}
                  {i % named === 0 && <text x={cx} y={H - 8} textAnchor="middle" fontSize={11} fill="var(--text-3)">{monthShort(d.month)}</text>}
                </g>
              );
            })}
            <line x1={L} x2={W - R} y1={y(0)} y2={y(0)} stroke="var(--border-strong)" strokeWidth={1} />
          </svg>
          {hover !== null && data[hover] && (
            <div className="chart-tip" style={{ left: `${((L + band * hover + band / 2) / W) * 100}%`, top: 0, transform: hover > data.length / 2 ? "translateX(-105%)" : "translateX(5%)" }}>
              <strong>{monthShort(data[hover].month)}</strong>
              {SERIES.map((s) => <div key={s.key} className="row gap-sm"><i style={{ width: 10, height: 10, borderRadius: 2, background: s.color, display: "inline-block" }} />{s.label}<span className="spacer" /><span className="num">{isMoney && "₹"}{plain(data[hover][s.key])}</span></div>)}
              {net && <div className="row gap-sm muted">{netName}<span className="spacer" /><span className="num">{isMoney && "₹"}{plain(data[hover].income - data[hover].expenses)}</span></div>}
            </div>
          )}
        </div>
      )}
    </div>
  );
}
