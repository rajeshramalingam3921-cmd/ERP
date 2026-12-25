"use client";
import { useEffect, useRef } from "react";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { Alert, Badge, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

type ChainStep = {
  stepOrder: number; roleId: string; roleName: string; label: string; status: "Pending" | "Approved" | "Rejected";
  decidedBy: string | null; decidedByName: string | null; decidedAt: string | null; comment: string | null;
};
type DocumentChain = {
  workflowId: string | null; workflowName: string | null; allStepsApproved: boolean; nextPendingStepOrder: number | null; steps: ChainStep[];
  yourTurn: boolean; earlier: ChainStep[];
};
type ChainedDocument = "Journal" | "PurchaseOrder" | "PurchaseOrderAmendment" | "SupplierInvoice" | "SalesOrder" | "ProductionOrder";

/**
 * The approval chain of a document, which the server picks from the document's own type and amount. `doc` is the document as the page holds it:
 * after every change of it (edited, submitted, approved) the chain is read again.
 */
export function useApprovalChain(entityType: ChainedDocument, doc: { id: string; status: string } | null | undefined) {
  const tl = useT();
  const c = useCompany();
  const { data, loading, error, reload } = useApi<DocumentChain>(doc ? `${c.base}/workflows/document/${entityType}/${doc.id}` : null);
  const seen = useRef(doc);
  useEffect(() => {
    if (doc && seen.current && seen.current !== doc) void reload();
    seen.current = doc;
  }, [doc, reload]);

  const chain = error ? null : data;
  const at = chain?.nextPendingStepOrder ? chain.steps.findIndex((s) => s.status === "Pending") : -1;
  const step = at < 0 ? null : { ...chain!.steps[at], number: at + 1, of: chain!.steps.length };
  const known = !loading && (!!data || !!error);
  return {
    chain, step,
    /** False while it is read, so that no button shows that the chain would change. When it cannot be read, the page's ordinary rule stands and the server decides. */
    known,
    /** Whether a chain covers the document: then it is sent for approval even where the company asks for none. */
    applies: !!chain?.workflowId,
    /** Whether the reader decides now: under a chain by their turn in it, otherwise by the rule of the page. */
    decides: (ordinary: boolean) => doc?.status === "PendingApproval" && known && (step ? chain!.yourTurn : ordinary),
    /** The button of a step that is not the last says so: the document takes effect only with the last one. */
    approveLabel: (last: string) => (step && step.number < step.of ? tl("Approve step {n} of {of}", { n: step.number, of: step.of }) : last),
    /** What to tell after approving: the page's own words when the document took effect. */
    approved: (status: string, done: string) => (status === "PendingApproval" ? tl("Your approval is recorded. The document now waits for the next step.") : done),
  };
}

/** Who approves the document in which order, and what was decided. Shows nothing for a document that never had a chain. */
export function ApprovalChainCard({ of, status }: { of: ReturnType<typeof useApprovalChain>; status: string }) {
  const tl = useT();
  const { chain, step } = of;
  if (!chain || (!chain.workflowId && chain.earlier.length === 0)) return null;
  return (
    <section className="card no-print" aria-label={tl("Approval chain")} data-testid="approval-chain">
      <div className="card-head">
        <h2>{tl("Approval chain")}{chain.workflowName && ` · ${chain.workflowName}`}</h2>
        {step && <Badge tone="warn">{tl("Step {n} of {of}", { n: step.number, of: step.of })}</Badge>}
      </div>
      {step && <Alert kind="info">{chain.yourTurn ? tl("It is your turn to decide on this step.") : tl("Waiting for someone with the role {role}.", { role: step.roleName })}</Alert>}
      {chain.workflowId && <Steps steps={chain.steps} />}
      <div className="card-body muted small">
        {chain.workflowId && status === "Draft" && <p>{tl("Once submitted, the document needs these approvals, one after another.")}</p>}
        {chain.workflowId && (status === "Draft" || step) && <p>{tl("Each step is decided by a different person, and nobody decides on a document they prepared or submitted.")}</p>}
        {chain.earlier.length > 0 && (
          <details>
            <summary>{tl("Earlier decisions that no longer count ({count})", { count: chain.earlier.length })}</summary>
            <Steps steps={chain.earlier} />
          </details>
        )}
      </div>
    </section>
  );
}

function Steps({ steps }: { steps: ChainStep[] }) {
  const tl = useT();
  return (
    <div className="table-wrap"><table className="table">
      <thead><tr><th>{tl("Step")}</th><th>{tl("Role")}</th><th>{tl("Status")}</th><th>{tl("Decided by")}</th><th>{tl("Comment")}</th></tr></thead>
      <tbody>{steps.map((s, n) => (
        <tr key={`${s.stepOrder}-${n}`}>
          <td>{s.stepOrder}. {s.label}</td><td>{s.roleName}</td><td><StatusBadge status={s.status} /></td>
          <td>{s.decidedBy ? <>{s.decidedByName ?? "—"}<div className="muted small">{dateTime(s.decidedAt)}</div></> : "—"}</td><td>{s.comment ?? ""}</td>
        </tr>
      ))}</tbody>
    </table></div>
  );
}
