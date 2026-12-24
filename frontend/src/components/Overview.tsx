"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { money, monthShort, qtyFmt, rupees } from "@/lib/format";
import type { Kpi, OverviewPeriod } from "@/lib/overviewTypes";
import { Field } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** The current month as yyyy-MM. */
export const thisMonth = () => new Date().toISOString().slice(0, 7);

export function fmtKpi(unit: Kpi["unit"], v: number | null | undefined): string {
  if (v === null || v === undefined) return "—";
  switch (unit) {
    case "inr": return rupees(v);
    case "ratio": return v.toFixed(2);
    case "percent": return `${v.toFixed(1)}%`;
    case "quantity": return qtyFmt(v);
    default: return v.toLocaleString("en-IN");
  }
}

/** Single-series trend line for a KPI card. Missing months are left as gaps; hover a point for its value. */
function Sparkline({ kpi, months }: { kpi: Kpi; months: string[] }) {
  const tl = useT();
  const [hover, setHover] = useState<number | null>(null);
  const pts = kpi.trend;
  const vals = pts.filter((v): v is number => v !== null);
  if (pts.length < 2 || vals.length === 0) return null;
  const W = 160, H = 36, P = 4;
  const lo = Math.min(...vals), hi = Math.max(...vals);
  const x = (i: number) => P + ((W - 2 * P) * i) / (pts.length - 1);
  const y = (v: number) => (hi === lo ? H / 2 : P + (H - 2 * P) * (1 - (v - lo) / (hi - lo)));
  let d = "";
  pts.forEach((v, i) => { if (v === null) return; d += `${d && pts[i - 1] !== null ? "L" : "M"}${x(i)},${y(v)} `; });
  return (
    <div className="spark">
      <svg viewBox={`0 0 ${W} ${H}`} width="100%" height={H} role="img" aria-label={`${tl("{name}, last {count} months:", { name: tl(kpi.label), count: pts.length })} ${pts.map((v, i) => `${monthShort(months[i])} ${fmtKpi(kpi.unit, v)}`).join(", ")}`}
        onMouseLeave={() => setHover(null)}>
        <path d={d} fill="none" stroke="var(--series-1)" strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" />
        {pts.map((v, i) => v === null ? null : (
          <g key={i} onMouseEnter={() => setHover(i)}>
            <rect x={x(i) - (W / pts.length) / 2} y={0} width={W / pts.length} height={H} fill="transparent" />
            {(hover === i || i === pts.length - 1) && <circle cx={x(i)} cy={y(v)} r={3.5} fill="var(--series-1)" stroke="var(--surface)" strokeWidth={2} />}
          </g>
        ))}
      </svg>
      {hover !== null && <div className="spark-tip">{monthShort(months[hover])}: {fmtKpi(kpi.unit, pts[hover])}</div>}
    </div>
  );
}

function Change({ kpi }: { kpi: Kpi }) {
  const tl = useT();
  if (kpi.value === null || kpi.previous === null) return null;
  if (kpi.previous === 0) return <span className="muted">{kpi.value === 0 ? tl("No change") : tl("Previous {value}", { value: fmtKpi(kpi.unit, 0) })}{" "}{tl("vs last month")}</span>;
  const pct = ((kpi.value - kpi.previous) / Math.abs(kpi.previous)) * 100;
  if (kpi.unit === "percent" || kpi.unit === "ratio") {
    const diff = kpi.value - kpi.previous;
    return <span>{diff >= 0 ? "▲" : "▼"} {Math.abs(diff).toFixed(kpi.unit === "ratio" ? 2 : 1)}{kpi.unit === "percent" ? tl(" pp") : ""}{" "}{tl("vs last month")}</span>;
  }
  return <span>{pct >= 0 ? "▲" : "▼"} {Math.abs(pct).toFixed(1)}{tl("% vs last month")}</span>;
}

/** A KPI note from the API. One note starts with a number ("3 item(s), now"), so the number is lifted out before translating. */
function noteText(tl: (text: string, vars?: Record<string, string>) => string, note: string) {
  const count = /^(\d+) item\(s\), now$/.exec(note)?.[1];
  return count ? tl("{count} item(s), now", { count }) : tl(note);
}

export function KpiCard({ kpi, months, href }: { kpi: Kpi; months: string[]; href?: string }) {
  const tl = useT();
  const value = fmtKpi(kpi.unit, kpi.value);
  return (
    <div className="card stat kpi-card">
      <div className="stat-label">{tl(kpi.label)}</div>
      <div className="stat-value">{href ? <Link href={href} style={{ color: "inherit" }}>{value}</Link> : value}</div>
      <div className="stat-sub"><Change kpi={kpi} /></div>
      <Sparkline kpi={kpi} months={months} />
      {kpi.note && <div className="stat-sub muted small">{noteText(tl, kpi.note)}</div>}
    </div>
  );
}

export function KpiRow({ kpis, months, links = {} }: { kpis: Kpi[]; months: string[]; links?: Record<string, string> }) {
  return <div className="kpi-row">{kpis.map((k) => <KpiCard key={k.key} kpi={k} months={months} href={links[k.key]} />)}</div>;
}

export function MonthPicker({ month, setMonth, period }: { month: string; setMonth: (m: string) => void; period?: OverviewPeriod }) {
  const tl = useT();
  return (
    <div className="filters">
      <Field label="Month"><input type="month" value={month} max={thisMonth()} onChange={(e) => e.target.value && setMonth(e.target.value)} /></Field>
      {period && <p className="muted small" style={{ alignSelf: "end" }}>{tl("Compared with {previous}; trends cover {from} to {to}.", { previous: monthShort(period.months[period.months.length - 2]), from: monthShort(period.months[0]), to: monthShort(period.months[period.months.length - 1]) })}</p>}
    </div>
  );
}

export function Panel({ title, link, linkLabel = "View all", children }: { title: string; link?: string; linkLabel?: string; children: React.ReactNode }) {
  const tl = useT();
  return (
    <section className="card" aria-label={title}>
      <div className="card-head"><h2>{title}</h2>{link && <Link href={link}>{tl(linkLabel)} →</Link>}</div>
      {children}
    </section>
  );
}

/** Horizontal share bars in one hue, each labelled with its name, amount and share; no legend needed. */
export function ShareBars({ rows, format = money }: { rows: { name: string; amount: number }[]; format?: (n: number) => string }) {
  const total = rows.reduce((n, r) => n + Math.max(0, r.amount), 0);
  const max = Math.max(1, ...rows.map((r) => r.amount));
  return (
    <ul className="share-bars">
      {rows.map((r) => (
        <li key={r.name} title={`${r.name}: ${format(r.amount)}`}>
          <div className="share-label"><span>{r.name}</span><span className="num">{format(r.amount)}{total > 0 && r.amount > 0 ? ` · ${((r.amount / total) * 100).toFixed(1)}%` : ""}</span></div>
          <div className="share-track"><div className="share-fill" style={{ width: `${Math.max(0, (r.amount / max) * 100)}%` }} /></div>
        </li>
      ))}
    </ul>
  );
}

/** Aging buckets as a table with each bucket's share. */
export function AgingTable({ a, link }: { a: { notDue: number; days1To30: number; days31To60: number; days61To90: number; over90: number; total: number }; link?: string }) {
  const tl = useT();
  const rows: [string, number][] = [[tl("Not yet due"), a.notDue], [tl("1–30 days overdue"), a.days1To30], [tl("31–60 days"), a.days31To60], [tl("61–90 days"), a.days61To90], [tl("Over 90 days"), a.over90]];
  const pct = (v: number) => (a.total ? `${((v / a.total) * 100).toFixed(1)}%` : "—");
  return (
    <table>
      <thead><tr><th>{tl("Bucket")}</th><th className="num">{tl("Amount")}</th><th className="num">{tl("Share")}</th></tr></thead>
      <tbody>{rows.map(([l, v]) => <tr key={l}><td>{l}</td><td className="num">{money(v)}</td><td className="num">{pct(v)}</td></tr>)}</tbody>
      <tfoot><tr><td>{link ? <Link href={link}>{tl("Total open")}</Link> : tl("Total open")}</td><td className="num">{money(a.total)}</td><td className="num">{a.total ? "100%" : "—"}</td></tr></tfoot>
    </table>
  );
}

export function QuickLinks({ base, links }: { base: string; links: { href: string; label: string; sub: string }[] }) {
  const tl = useT();
  return (
    <div className="quick-links">
      {links.map((l) => <Link key={l.href} href={`${base}/${l.href}`} className="card quick-link"><strong>{tl(l.label)}</strong><span className="muted small">{tl(l.sub)}</span></Link>)}
    </div>
  );
}
