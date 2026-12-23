"use client";
import { useState } from "react";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useCompany } from "@/lib/company";
import { date, MODE_LABEL, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { Alert, Badge, Empty, Loading, PageHeader, StatusBadge, Tabs } from "@/components/ui";

type Customer360Profile = {
  id: string;
  code: string;
  name: string;
  legalName: string | null;
  gstin: string | null;
  pan: string | null;
  stateCode: string | null;
  gstTreatment: string;
  billingAddress: string | null;
  shippingAddress: string | null;
  email: string | null;
  phone: string | null;
  paymentTermsDays: number;
  creditLimit: number | null;
  salespersonId: string | null;
  salespersonName: string | null;
  isActive: boolean;
  createdAt: string;
};

type Customer360Financials = {
  totalInvoiced: number;
  totalReceived: number;
  totalCreditNotes: number;
  totalDebitNotes: number;
  outstandingBalance: number;
  overdueBalance: number;
  openOrdersValue: number;
  creditLimit: number | null;
  creditAvailable: number | null;
};

type Customer360LeadRow = {
  id: string;
  code: string;
  name: string;
  stage: string;
  expectedValue: number;
  source: string | null;
  campaignId: string | null;
  campaignName: string | null;
  createdAt: string;
};

type Customer360QuotationRow = {
  id: string;
  number: string | null;
  quoteDate: string;
  validUntil: string | null;
  status: string;
  totalAmount: number;
};

type Customer360OrderRow = {
  id: string;
  number: string | null;
  orderDate: string;
  expectedDeliveryDate: string | null;
  customerPoNumber: string | null;
  status: string;
  totalAmount: number;
};

type Customer360InvoiceRow = {
  id: string;
  number: string | null;
  invoiceDate: string;
  dueDate: string;
  status: string;
  totalAmount: number;
  paidAmount: number;
  balanceDue: number;
  isOverdue: boolean;
};

type Customer360ReceiptRow = {
  id: string;
  number: string | null;
  receiptDate: string;
  mode: string;
  reference: string | null;
  status: string;
  amount: number;
  tdsAmount: number;
};

type Customer360TicketRow = {
  id: string;
  number: string;
  subject: string;
  priority: string;
  status: string;
  openedOn: string;
  dueOn: string | null;
  resolvedOn: string | null;
  contractRef: string | null;
};

type Customer360ContractRow = {
  id: string;
  number: string | null;
  kind: string;
  startDate: string;
  endDate: string;
  contractValue: number;
  visitsIncluded: number | null;
  status: string;
};

type Customer360DocumentRow = {
  id: string;
  docNumber: string;
  title: string;
  category: string;
  status: string;
  currentVersionNo: number;
  expiryDate: string | null;
  createdAt: string;
};

type Customer360 = {
  customer: Customer360Profile;
  financials: Customer360Financials;
  leads: Customer360LeadRow[];
  quotations: Customer360QuotationRow[];
  salesOrders: Customer360OrderRow[];
  salesInvoices: Customer360InvoiceRow[];
  receipts: Customer360ReceiptRow[];
  serviceTickets: Customer360TicketRow[];
  serviceContracts: Customer360ContractRow[];
  documents: Customer360DocumentRow[];
};

type TabId = "overview" | "orders" | "billing" | "service" | "leads" | "documents";

const PRIORITY_TONE: Record<string, "neutral" | "info" | "warn" | "bad"> = {
  Low: "neutral",
  Medium: "info",
  High: "warn",
  Urgent: "bad",
};

export default function Customer360Page() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const [tab, setTab] = useState<TabId>("overview");
  const { data, loading, error } = useApi<Customer360>(`${c.base}/crm/customers/${id}/360`);

  if (loading && !data) return <Loading label="Loading Customer 360°…" />;
  if (error || !data) return <Alert>{error ?? "Customer not found."}</Alert>;

  const { customer, financials, leads, quotations, salesOrders, salesInvoices, receipts, serviceTickets, serviceContracts, documents } = data;

  return (
    <div className="stack">
      <PageHeader
        title={`${customer.name}`}
        subtitle={
          <span className="row wrap gap-sm">
            <span className="mono">{customer.code}</span>
            {customer.gstin && <>· <span className="mono">GSTIN {customer.gstin}</span></>}
            {customer.stateCode && <>· State {customer.stateCode}</>}
            <Badge tone={customer.isActive ? "good" : "neutral"}>{customer.isActive ? "Active" : "Inactive"}</Badge>
          </span>
        }
        actions={
          <>
            <Link className="btn btn-ghost" href={`${c.path}/customers`}>All Customers</Link>
            {c.has("sales.view") && (
              <Link className="btn btn-secondary" href={`${c.path}/reports/customer-ledger?customer=${customer.id}`}>
                Customer Ledger
              </Link>
            )}
          </>
        }
      />

      <div className="grid grid-4">
        <div className="stat card">
          <div className="stat-label">Outstanding Balance</div>
          <div className={`stat-value ${financials.overdueBalance > 0 ? "neg" : ""}`}>₹{money(financials.outstandingBalance)}</div>
          <div className="stat-sub">
            {financials.overdueBalance > 0 ? `Overdue: ₹${money(financials.overdueBalance)}` : "No overdue invoices"}
          </div>
        </div>
        <div className="stat card">
          <div className="stat-label">Total Invoiced (Posted)</div>
          <div className="stat-value">₹{money(financials.totalInvoiced)}</div>
          <div className="stat-sub">Received: ₹{money(financials.totalReceived)}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Approved Open Orders</div>
          <div className="stat-value">₹{money(financials.openOrdersValue)}</div>
          <div className="stat-sub">Payment terms: {customer.paymentTermsDays} days</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Credit Available</div>
          <div className="stat-value">
            {financials.creditAvailable === null ? "No limit" : `₹${money(financials.creditAvailable)}`}
          </div>
          <div className="stat-sub">
            {financials.creditLimit === null ? "Unrestricted credit" : `Credit limit: ₹${money(financials.creditLimit)}`}
          </div>
        </div>
      </div>

      <Tabs<TabId>
        tabs={[
          { id: "overview", label: "Overview" },
          { id: "orders", label: `Quotations & Orders (${quotations.length + salesOrders.length})` },
          { id: "billing", label: `Invoices & Receipts (${salesInvoices.length + receipts.length})` },
          { id: "service", label: `Service & AMC (${serviceTickets.length + serviceContracts.length})` },
          { id: "leads", label: `CRM Leads (${leads.length})` },
          { id: "documents", label: `Documents (${documents.length})` },
        ]}
        value={tab}
        onChange={setTab}
      />

      {tab === "overview" && (
        <div className="grid grid-2">
          <div className="card">
            <div className="card-head"><h2>Customer Profile</h2></div>
            <div className="card-body">
              <table>
                <tbody>
                  <tr><td className="muted">Customer Code</td><td className="mono">{customer.code}</td></tr>
                  <tr><td className="muted">Legal Name</td><td>{customer.legalName ?? customer.name}</td></tr>
                  <tr><td className="muted">GST Treatment</td><td>{customer.gstTreatment}</td></tr>
                  <tr><td className="muted">GSTIN / PAN</td><td className="mono">{customer.gstin ?? "—"} / {customer.pan ?? "—"}</td></tr>
                  <tr><td className="muted">Email / Phone</td><td>{customer.email ?? "—"} · {customer.phone ?? "—"}</td></tr>
                  <tr><td className="muted">Account Manager</td><td>{customer.salespersonName ?? "Unassigned"}</td></tr>
                  <tr><td className="muted">Billing Address</td><td>{customer.billingAddress ?? "—"}</td></tr>
                  <tr><td className="muted">Shipping Address</td><td>{customer.shippingAddress ?? "—"}</td></tr>
                  <tr><td className="muted">Customer Since</td><td>{date(customer.createdAt)}</td></tr>
                </tbody>
              </table>
            </div>
          </div>

          <div className="card">
            <div className="card-head"><h2>Account Summary</h2></div>
            <div className="card-body">
              <table>
                <tbody>
                  <tr><td className="muted">Posted Sales Invoices</td><td className="num">₹{money(financials.totalInvoiced)}</td></tr>
                  <tr><td className="muted">Posted Debit Notes (+)</td><td className="num">₹{money(financials.totalDebitNotes)}</td></tr>
                  <tr><td className="muted">Posted Credit Notes (−)</td><td className="num">₹{money(financials.totalCreditNotes)}</td></tr>
                  <tr><td className="muted">Posted Receipts &amp; TDS (−)</td><td className="num">₹{money(financials.totalReceived)}</td></tr>
                  <tr><td><strong>GL Receivable Balance</strong></td><td className="num"><strong>₹{money(financials.outstandingBalance)}</strong></td></tr>
                  <tr><td className="muted">Active Service Contracts</td><td className="num">{serviceContracts.filter((x) => x.status === "Active").length}</td></tr>
                  <tr><td className="muted">Open Service Tickets</td><td className="num">{serviceTickets.filter((x) => x.status === "Open" || x.status === "InProgress").length}</td></tr>
                  <tr><td className="muted">Converted CRM Leads</td><td className="num">{leads.length}</td></tr>
                  <tr><td className="muted">Linked Documents</td><td className="num">{documents.length}</td></tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {tab === "orders" && (
        <div className="stack">
          <div className="card">
            <div className="card-head">
              <h2>Sales Quotations</h2>
              <Link className="btn btn-ghost" href={`${c.path}/quotations`}>Open Quotations</Link>
            </div>
            {quotations.length === 0 ? (
              <Empty title="No quotations for this customer." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr><th>Number</th><th>Quote Date</th><th>Valid Until</th><th>Status</th><th className="num">Total (₹)</th></tr>
                  </thead>
                  <tbody>
                    {quotations.map((q) => (
                      <tr key={q.id}>
                        <td className="mono">{q.number ?? "Draft"}</td>
                        <td>{date(q.quoteDate)}</td>
                        <td>{q.validUntil ? date(q.validUntil) : "—"}</td>
                        <td><StatusBadge status={q.status} /></td>
                        <td className="num">{money(q.totalAmount)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>

          <div className="card">
            <div className="card-head">
              <h2>Sales Orders</h2>
              <Link className="btn btn-ghost" href={`${c.path}/sales-orders`}>Open Sales Orders</Link>
            </div>
            {salesOrders.length === 0 ? (
              <Empty title="No sales orders for this customer." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr><th>Number</th><th>Order Date</th><th>Expected Delivery</th><th>Customer PO</th><th>Status</th><th className="num">Total (₹)</th></tr>
                  </thead>
                  <tbody>
                    {salesOrders.map((o) => (
                      <tr key={o.id}>
                        <td className="mono">{o.number ?? "Draft"}</td>
                        <td>{date(o.orderDate)}</td>
                        <td>{o.expectedDeliveryDate ? date(o.expectedDeliveryDate) : "—"}</td>
                        <td className="mono">{o.customerPoNumber ?? "—"}</td>
                        <td><StatusBadge status={o.status} /></td>
                        <td className="num">{money(o.totalAmount)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>
      )}

      {tab === "billing" && (
        <div className="stack">
          <div className="card">
            <div className="card-head">
              <h2>Sales Invoices</h2>
              <Link className="btn btn-ghost" href={`${c.path}/sales-invoices`}>Open Sales Invoices</Link>
            </div>
            {salesInvoices.length === 0 ? (
              <Empty title="No sales invoices yet." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Invoice #</th>
                      <th>Date</th>
                      <th>Due Date</th>
                      <th>Status</th>
                      <th className="num">Total (₹)</th>
                      <th className="num">Allocated (₹)</th>
                      <th className="num">Balance Due (₹)</th>
                    </tr>
                  </thead>
                  <tbody>
                    {salesInvoices.map((inv) => (
                      <tr key={inv.id}>
                        <td className="mono">{inv.number ?? "Draft"}</td>
                        <td>{date(inv.invoiceDate)}</td>
                        <td>
                          {date(inv.dueDate)}{" "}
                          {inv.isOverdue && <Badge tone="bad">Overdue</Badge>}
                        </td>
                        <td><StatusBadge status={inv.status} /></td>
                        <td className="num">{money(inv.totalAmount)}</td>
                        <td className="num">{money(inv.paidAmount)}</td>
                        <td className="num"><strong>{money(inv.balanceDue)}</strong></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>

          <div className="card">
            <div className="card-head">
              <h2>Customer Receipts</h2>
              <Link className="btn btn-ghost" href={`${c.path}/customer-receipts`}>Open Receipts</Link>
            </div>
            {receipts.length === 0 ? (
              <Empty title="No customer receipts recorded." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Receipt #</th>
                      <th>Date</th>
                      <th>Mode</th>
                      <th>Reference</th>
                      <th>Status</th>
                      <th className="num">Cash / Bank (₹)</th>
                      <th className="num">TDS (₹)</th>
                    </tr>
                  </thead>
                  <tbody>
                    {receipts.map((r) => (
                      <tr key={r.id}>
                        <td className="mono">{r.number ?? "Draft"}</td>
                        <td>{date(r.receiptDate)}</td>
                        <td>{MODE_LABEL[r.mode] ?? r.mode}</td>
                        <td className="mono">{r.reference ?? "—"}</td>
                        <td><StatusBadge status={r.status} /></td>
                        <td className="num">{money(r.amount)}</td>
                        <td className="num">{money(r.tdsAmount)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>
      )}

      {tab === "service" && (
        <div className="stack">
          <div className="card">
            <div className="card-head">
              <h2>Service Contracts &amp; AMC</h2>
              <Link className="btn btn-ghost" href={`${c.path}/service-contracts`}>Open Contracts</Link>
            </div>
            {serviceContracts.length === 0 ? (
              <Empty title="No service or AMC contracts for this customer." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr><th>Contract #</th><th>Type</th><th>Period</th><th className="num">Visits</th><th className="num">Value (₹)</th><th>Status</th></tr>
                  </thead>
                  <tbody>
                    {serviceContracts.map((sc) => (
                      <tr key={sc.id}>
                        <td className="mono">{sc.number ?? "Draft"}</td>
                        <td>{sc.kind}</td>
                        <td>{date(sc.startDate)} – {date(sc.endDate)}</td>
                        <td className="num">{sc.visitsIncluded ?? "Unlimited"}</td>
                        <td className="num">{money(sc.contractValue)}</td>
                        <td><StatusBadge status={sc.status} /></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>

          <div className="card">
            <div className="card-head">
              <h2>Service &amp; Support Tickets</h2>
              <Link className="btn btn-ghost" href={`${c.path}/service-tickets`}>Open Tickets</Link>
            </div>
            {serviceTickets.length === 0 ? (
              <Empty title="No service tickets logged for this customer." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr><th>Ticket #</th><th>Subject</th><th>Priority</th><th>Status</th><th>Opened</th><th>Due</th><th>Resolved</th><th>Contract</th></tr>
                  </thead>
                  <tbody>
                    {serviceTickets.map((t) => (
                      <tr key={t.id}>
                        <td className="mono">{t.number}</td>
                        <td><strong>{t.subject}</strong></td>
                        <td><Badge tone={PRIORITY_TONE[t.priority] ?? "neutral"}>{t.priority}</Badge></td>
                        <td><StatusBadge status={t.status} /></td>
                        <td>{date(t.openedOn)}</td>
                        <td>{t.dueOn ? date(t.dueOn) : "—"}</td>
                        <td>{t.resolvedOn ? date(t.resolvedOn) : "—"}</td>
                        <td className="mono">{t.contractRef ?? "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>
      )}

      {tab === "leads" && (
        <div className="card">
          <div className="card-head">
            <h2>Originating &amp; Linked CRM Leads</h2>
            <Link className="btn btn-ghost" href={`${c.path}/crm`}>Open CRM Leads</Link>
          </div>
          {leads.length === 0 ? (
            <Empty title="No CRM leads linked to this customer." />
          ) : (
            <div className="table-wrap">
              <table>
                <thead>
                  <tr><th>Code</th><th>Opportunity</th><th>Stage</th><th>Source</th><th>Campaign</th><th className="num">Value (₹)</th><th>Created</th></tr>
                </thead>
                <tbody>
                  {leads.map((l) => (
                    <tr key={l.id}>
                      <td className="mono">{l.code}</td>
                      <td><strong>{l.name}</strong></td>
                      <td><Badge tone={l.stage === "Won" ? "good" : l.stage === "Lost" ? "bad" : "info"}>{l.stage}</Badge></td>
                      <td>{l.source ?? "—"}</td>
                      <td>{l.campaignName ?? "—"}</td>
                      <td className="num">{money(l.expectedValue)}</td>
                      <td>{date(l.createdAt)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}

      {tab === "documents" && (
        <div className="card">
          <div className="card-head">
            <h2>Controlled Documents</h2>
            {c.has("documents.view") && <Link className="btn btn-ghost" href={`${c.path}/documents`}>Open Document Library</Link>}
          </div>
          {documents.length === 0 ? (
            <Empty title="No linked customer documents." />
          ) : (
            <div className="table-wrap">
              <table>
                <thead>
                  <tr><th>Doc #</th><th>Title</th><th>Category</th><th>Version</th><th>Status</th><th>Expiry</th><th>Created</th></tr>
                </thead>
                <tbody>
                  {documents.map((doc) => (
                    <tr key={doc.id}>
                      <td className="mono">{doc.docNumber}</td>
                      <td><strong>{doc.title}</strong></td>
                      <td>{doc.category}</td>
                      <td className="mono">v{doc.currentVersionNo}</td>
                      <td><StatusBadge status={doc.status} /></td>
                      <td>{doc.expiryDate ? date(doc.expiryDate) : "—"}</td>
                      <td>{date(doc.createdAt)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
