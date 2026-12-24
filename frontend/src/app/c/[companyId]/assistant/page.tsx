"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Field, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

type Answer = {
  intent: string; title: string; summary: string; facts: { label: string; value: string }[];
  rows: { label: string; detail: string | null; value: string | null; link: string | null }[]; link: string | null;
  actions: { id: string; label: string; explanation: string }[]; denied: boolean; source: string;
};
type Topic = { intent: string; example: string; available: boolean };

export default function AssistantPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const topics = useApi<Topic[]>(`${c.base}/assistant/topics`, { written: true });
  const [question, setQuestion] = useState("");
  const [answers, setAnswers] = useState<{ q: string; a: Answer }[]>([]);
  const [branchId, setBranchId] = useState(defaultBranchId(c.branches));
  const key = useRef(newIdempotencyKey());
  const act = useAction();
  const ask = (q: string) => act.run(async () => {
    if (!q.trim()) return;
    const a = await api<Answer>(`${c.base}/assistant/ask`, { method: "POST", body: { question: q } });
    setAnswers((prev) => [{ q, a }, ...prev].slice(0, 10));
    setQuestion("");
  });
  const draftRequisition = () => act.run(async () => {
    const r = await api<{ id: string }>(`${c.base}/assistant/actions/draft-requisition`, { method: "POST", headers: { "Idempotency-Key": key.current }, body: { branchId } });
    key.current = newIdempotencyKey();
    router.push(`${c.path}/purchase-requisitions/${r.id}`);
  }, tl("Requisition drafted. Review it, then submit it for approval."));
  return (
    <>
      <PageHeader title="Business assistant" subtitle="Ask about approvals, stock, receivables, payables, cash, profit, sales, contracts, shipments and maintenance." />
      <Alert kind="info">{tl("The assistant runs inside Vornlo and sends nothing to an outside AI service. It answers only from data your role can see, names its source, and never posts, approves or submits anything: its suggestions create drafts for a person to review.")}</Alert>
      <form className="row gap-sm" onSubmit={(e) => { e.preventDefault(); void ask(question); }}>
        <input aria-label={tl("Question")} style={{ flex: 1 }} value={question} maxLength={500} placeholder={tl("e.g. {question}", { question: "Which customers are overdue?" })} onChange={(e) => setQuestion(e.target.value)} />
        <Button variant="primary" type="submit" busy={act.busy}>{tl("Ask")}</Button>
      </form>
      <div className="row gap-sm" style={{ flexWrap: "wrap" }}>
        {(topics.data ?? []).filter((t) => t.available).map((t) => <Button key={t.intent} variant="ghost" onClick={() => void ask(t.example)}>{t.example}</Button>)}
      </div>
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="stack" style={{ marginTop: 16 }}>
        {answers.map(({ q, a }, n) => (
          <div className="card card-body stack" key={answers.length - n}>
            <p className="small muted">{tl("You asked: {q}", { q: (topics.data ?? []).some((t) => t.example === q) ? tl(q) : q })}</p>
            <h3>{tl(a.title)} {a.denied && <Badge>{tl("Not available")}</Badge>}</h3>
            <p>{tl(a.summary)}</p>
            {a.facts.length > 0 && <dl className="form-grid">{a.facts.map((f) => <div key={f.label}><dt>{tl(f.label)}</dt><dd>{f.value}</dd></div>)}</dl>}
            {a.rows.length > 0 && <div className="table-wrap"><table><tbody>{a.rows.map((r, i) => (
              <tr key={i}><td>{r.link ? <Link href={`${c.path}/${r.link}`}>{r.label}</Link> : r.label}</td><td className="small muted">{r.detail ?? ""}</td><td className="num">{r.value ?? ""}</td></tr>
            ))}</tbody></table></div>}
            {a.actions.map((x) => (
              <div className="stack" key={x.id}>
                <p className="small">{tl(x.explanation)}</p>
                {x.id === "draft-requisition" && <div className="row gap-sm wrap" style={{ alignItems: "flex-end" }}><BranchSelect value={branchId} onChange={setBranchId} />
                  <Button busy={act.busy} onClick={() => void draftRequisition()}>{x.label}</Button></div>}
              </div>))}
            <p className="small muted">{tl("Source: {source}", { source: tl(a.source) })}{a.link && <> · <Link href={`${c.path}/${a.link}`}>{tl("Open the full report")}</Link></>}</p>
          </div>
        ))}
      </div>
      {!answers.length && <Field label="Tip"><span className="muted">{tl("Pick a suggested question above, or type your own in English.")}</span></Field>}
    </>
  );
}
