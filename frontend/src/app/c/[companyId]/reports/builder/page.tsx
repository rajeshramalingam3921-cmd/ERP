"use client";
import { useEffect, useMemo, useState, type ReactNode } from "react";
import { api, download, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { useT, rich } from "@/lib/i18n";

type ReportColumnDef = {
  key: string;
  label: string;
  type: "string" | "number" | "date";
  aggregatable: boolean;
};

type ReportSourceDef = {
  key: string;
  label: string;
  module: string;
  requiredPermission: string;
  columns: ReportColumnDef[];
};

type ReportBuilderResult = {
  dataSource: string;
  sourceLabel: string;
  columns: ReportColumnDef[];
  rows: Record<string, string | number | null | undefined>[];
  totals: Record<string, number>;
  rowCount: number;
  truncated: boolean;
  groupBy: string | null;
  generatedAtUtc: string;
  currency: string;
};

type SavedReportFilters = {
  from?: string | null;
  to?: string | null;
  status?: string | null;
  search?: string | null;
};

type SavedReportDto = {
  id: string;
  name: string;
  description: string | null;
  dataSource: string;
  columns: string[];
  filters: SavedReportFilters;
  groupBy: string | null;
  sortBy: string | null;
  sortDescending: boolean;
  isShared: boolean;
  createdBy: string | null;
  createdByName: string | null;
  createdAt: string;
  updatedAt: string | null;
};

const SAVE_WRITE_PERMISSIONS = [
  "company.manage",
  "accounts.manage",
  "journal.create",
  "journal.approve",
  "purchase.create",
  "purchase.approve",
  "sales.create",
  "sales.approve",
  "inventory.adjust",
  "budget.manage",
  "hr.manage",
  "payroll.manage",
  "quality.manage",
  "maintenance.manage",
  "ehs.manage",
  "documents.manage",
];

const SOURCE_STATUSES: Record<string, string[]> = {
  journals: ["Draft", "PendingApproval", "Posted", "Reversed", "Cancelled"],
  "sales-invoices": ["Draft", "PendingApproval", "Posted", "Cancelled"],
  "supplier-invoices": ["Draft", "PendingApproval", "Posted", "Cancelled"],
  "purchase-orders": ["Draft", "PendingApproval", "Approved", "Closed", "Cancelled"],
  "sales-orders": ["Draft", "PendingApproval", "Approved", "Closed", "Cancelled"],
  "production-orders": ["Draft", "PendingApproval", "Released", "InProgress", "Completed", "Cancelled"],
  employees: ["Active", "Exited"],
  shipments: ["Planned", "InTransit", "Delivered", "Cancelled"],
  projects: ["Planned", "Active", "OnHold", "Completed", "Cancelled"],
  "ehs-incidents": ["Reported", "UnderInvestigation", "ActionAssigned", "Closed"],
  documents: ["Draft", "InReview", "Published", "Archived"],
};

const MONO_COLUMNS = new Set(["number", "code", "docNumber", "itemCode", "branchCode", "vehicleNumber"]);
const COUNT_OR_QTY_COLUMNS = new Set(["count", "currentVersionNo", "plannedQty", "completedQty", "scrapQty"]);

/** Columns that hold a fixed word of the system (not something a person typed). */
const WORD_COLUMNS = new Set(["kind", "severity", "employmentType", "category", "injuryReported"]);

function formatCellValue(tl: ReturnType<typeof useT>, col: ReportColumnDef, val: string | number | null | undefined): ReactNode {
  if (val === null || val === undefined || val === "") return <span className="muted">—</span>;
  if (col.key === "status") return <StatusBadge status={String(val)} />;
  if (col.type === "date") return date(String(val));
  if (col.type === "number") {
    const n = typeof val === "number" ? val : Number(val);
    if (Number.isNaN(n)) return String(val);
    return COUNT_OR_QTY_COLUMNS.has(col.key) ? qtyFmt(n) : money(n);
  }
  if (WORD_COLUMNS.has(col.key)) return tl(words(String(val)));
  if (MONO_COLUMNS.has(col.key)) return <span className="mono">{String(val)}</span>;
  return String(val);
}

function formatTotalValue(col: ReportColumnDef, val: number): string {
  return COUNT_OR_QTY_COLUMNS.has(col.key) ? qtyFmt(val) : money(val);
}

export default function ReportBuilderPage() {
  const tl = useT();
  const columnLabel = (columns: ReportColumnDef[] | undefined, key: string) => { const col = columns?.find((x) => x.key === key); return col ? tl(col.label) : key; };
  const c = useCompany();
  const { data: sources, error: sourcesError, loading: sourcesLoading } = useApi<ReportSourceDef[]>(`${c.base}/report-builder/sources`);
  const canViewSaved = c.has("reports.view");
  const canSave = canViewSaved && SAVE_WRITE_PERMISSIONS.some((p) => c.has(p));
  const { data: savedReports, error: savedError, reload: reloadSaved } = useApi<SavedReportDto[]>(
    canViewSaved ? `${c.base}/report-builder/saved` : null,
  );

  const [sourceKey, setSourceKey] = useState("");
  const [selectedCols, setSelectedCols] = useState<string[]>([]);
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [status, setStatus] = useState("");
  const [search, setSearch] = useState("");
  const [groupBy, setGroupBy] = useState("");
  const [sortBy, setSortBy] = useState("");
  const [sortDesc, setSortDesc] = useState(true);
  const [activeSavedId, setActiveSavedId] = useState<string | null>(null);

  // Save modal state
  const [saveModalOpen, setSaveModalOpen] = useState(false);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [reportName, setReportName] = useState("");
  const [reportDesc, setReportDesc] = useState("");
  const [isShared, setIsShared] = useState(true);

  const saveAct = useAction();
  const exportAct = useAction();

  // Initialize default data source once sources load
  useEffect(() => {
    if (!sources || sources.length === 0) return;
    if (!sourceKey || !sources.some((s) => s.key === sourceKey)) {
      const first = sources[0];
      setSourceKey(first.key);
      setSelectedCols(first.columns.map((col) => col.key));
      setGroupBy("");
      setSortBy("");
      setStatus("");
    }
  }, [sources, sourceKey]);

  const currentSource = useMemo(
    () => (sources ?? []).find((s) => s.key === sourceKey) ?? null,
    [sources, sourceKey],
  );

  const handleSourceChange = (nextKey: string) => {
    const next = (sources ?? []).find((s) => s.key === nextKey);
    setSourceKey(nextKey);
    setSelectedCols(next ? next.columns.map((col) => col.key) : []);
    setStatus("");
    setGroupBy("");
    setSortBy("");
    setActiveSavedId(null);
  };

  const toggleColumn = (colKey: string) => {
    setSelectedCols((prev) => {
      if (prev.includes(colKey)) {
        if (prev.length <= 1) return prev; // Keep at least one column selected
        return prev.filter((k) => k !== colKey);
      }
      if (!currentSource) return [...prev, colKey];
      // Preserve canonical source column order when adding back
      const set = new Set([...prev, colKey]);
      return currentSource.columns.map((col) => col.key).filter((k) => set.has(k));
    });
  };

  const selectAllColumns = () => {
    if (!currentSource) return;
    setSelectedCols(currentSource.columns.map((col) => col.key));
  };

  const queryParams = useMemo(
    () => ({
      source: sourceKey || undefined,
      columns: selectedCols.length > 0 ? selectedCols.join(",") : undefined,
      from: from || undefined,
      to: to || undefined,
      status: status || undefined,
      search: search.trim() || undefined,
      groupBy: groupBy || undefined,
      sortBy: sortBy || undefined,
      sortDesc,
    }),
    [sourceKey, selectedCols, from, to, status, search, groupBy, sortBy, sortDesc],
  );

  const runPath = sourceKey ? `${c.base}/report-builder/run${qs(queryParams)}` : null;
  const { data: result, error: runError, loading: runLoading, reload: reloadRun } = useApi<ReportBuilderResult>(runPath);

  const exportReport = (format: "csv" | "pdf" | "xlsx") =>
    exportAct.run(async () => {
      if (!sourceKey) return;
      const ext = format === "xlsx" ? "xlsx" : format;
      await download(
        `${c.base}/report-builder/run${qs({ ...queryParams, format })}`,
        `report_${sourceKey}.${ext}`,
      );
    });

  const openSaveModal = (asUpdate: boolean) => {
    saveAct.setError(null);
    if (asUpdate && activeSavedId) {
      const existing = (savedReports ?? []).find((r) => r.id === activeSavedId);
      if (existing) {
        setEditingId(existing.id);
        setReportName(existing.name);
        setReportDesc(existing.description ?? "");
        setIsShared(existing.isShared);
        setSaveModalOpen(true);
        return;
      }
    }
    setEditingId(null);
    setReportName(currentSource ? tl("{label} report", { label: tl(currentSource.label) }) : "");
    setReportDesc("");
    setIsShared(true);
    setSaveModalOpen(true);
  };

  const submitSave = () =>
    saveAct.run(async () => {
      const body = {
        name: reportName.trim(),
        description: reportDesc.trim() || null,
        dataSource: sourceKey,
        columns: selectedCols,
        filters: {
          from: from || null,
          to: to || null,
          status: status || null,
          search: search.trim() || null,
        },
        groupBy: groupBy || null,
        sortBy: sortBy || null,
        sortDescending: sortDesc,
        isShared,
      };

      const saved = editingId
        ? await api<SavedReportDto>(`${c.base}/report-builder/saved/${editingId}`, { method: "PUT", body })
        : await api<SavedReportDto>(`${c.base}/report-builder/saved`, { method: "POST", body });

      setActiveSavedId(saved.id);
      setSaveModalOpen(false);
      await reloadSaved();
    }, editingId ? tl("Saved report updated.") : tl("Report definition saved."));

  const loadSavedReport = (r: SavedReportDto) => {
    const src = (sources ?? []).find((s) => s.key === r.dataSource);
    setSourceKey(r.dataSource);
    setSelectedCols(r.columns.length > 0 ? r.columns : (src?.columns.map((col) => col.key) ?? []));
    setFrom(r.filters?.from ?? "");
    setTo(r.filters?.to ?? "");
    setStatus(r.filters?.status ?? "");
    setSearch(r.filters?.search ?? "");
    setGroupBy(r.groupBy ?? "");
    setSortBy(r.sortBy ?? "");
    setSortDesc(r.sortDescending);
    setActiveSavedId(r.id);
  };

  const deleteSavedReport = (r: SavedReportDto) =>
    saveAct.run(async () => {
      await api(`${c.base}/report-builder/saved/${r.id}`, { method: "DELETE" });
      if (activeSavedId === r.id) setActiveSavedId(null);
      await reloadSaved();
    }, tl("Deleted saved report \"{name}\".", { name: r.name }));

  const resetFilters = () => {
    setFrom("");
    setTo("");
    setStatus("");
    setSearch("");
    setGroupBy("");
    setSortBy("");
    setSortDesc(true);
    if (currentSource) setSelectedCols(currentSource.columns.map((col) => col.key));
    setActiveSavedId(null);
  };

  const sortOptions = useMemo(() => {
    if (!currentSource) return [];
    if (groupBy) {
      const groupCol = currentSource.columns.find((col) => col.key === groupBy);
      const aggCols = currentSource.columns.filter((col) => col.aggregatable && selectedCols.includes(col.key));
      const effectiveAgg = aggCols.length > 0 ? aggCols : currentSource.columns.filter((col) => col.aggregatable);
      return [
        ...(groupCol ? [groupCol] : []),
        { key: "count", label: "Count", type: "number" as const, aggregatable: true },
        ...effectiveAgg,
      ];
    }
    return currentSource.columns.filter((col) => selectedCols.includes(col.key));
  }, [currentSource, groupBy, selectedCols]);

  const statusChoices = SOURCE_STATUSES[sourceKey] ?? [];
  const hasTotals = result ? Object.keys(result.totals).length > 0 : false;
  const activeSaved = (savedReports ?? []).find((r) => r.id === activeSavedId) ?? null;

  return (
    <div className="stack">
      <PageHeader
        title="Custom report builder"
        subtitle="Build, filter, group and export live reports across authorized ERP data sources, and save reusable definitions."
        actions={
          <>
            {canSave && (
              <>
                {activeSaved && (
                  <Button variant="secondary" disabled={!sourceKey} onClick={() => openSaveModal(true)}>
                    {tl("Update “{name}”", { name: activeSaved.name })}
                  </Button>
                )}
                <Button variant="primary" disabled={!sourceKey} onClick={() => openSaveModal(false)}>
                  {tl("Save report")}
                </Button>
              </>
            )}
            <Button variant="secondary" disabled={!sourceKey || runLoading} busy={exportAct.busy} onClick={() => void exportReport("csv")}>
              {tl("Export CSV")}
            </Button>
            <Button variant="secondary" disabled={!sourceKey || runLoading} busy={exportAct.busy} onClick={() => void exportReport("pdf")}>
              {tl("Export PDF")}
            </Button>
          </>
        }
      />

      <Alert>{sourcesError}</Alert>
      <Alert>{savedError}</Alert>
      <Alert>{exportAct.error}</Alert>
      {!saveModalOpen && <Alert>{saveAct.error}</Alert>}
      <Alert kind="success">{saveAct.notice}</Alert>

      {sourcesLoading && !sources ? (
        <Loading label="Loading authorized data sources…" />
      ) : (sources ?? []).length === 0 ? (
        <Empty title="No report data sources are available for your role.">
          {tl("Ask your company administrator to grant view permissions for the modules you need to report on.")}
        </Empty>
      ) : (
        <div className="stack">
          {/* Saved reports library */}
          {canViewSaved && (
            <div className="card">
              <div className="card-head">
                <h2>{tl("Saved reports ({count})", { count: (savedReports ?? []).length })}</h2>
                {activeSaved && (
                  <div className="row gap-sm">
                    <Badge tone="info">{tl("Loaded: {name}", { name: activeSaved.name })}</Badge>
                    <Button variant="ghost" onClick={resetFilters}>{tl("Clear selection")}</Button>
                  </div>
                )}
              </div>
              {(savedReports ?? []).length === 0 ? (
                <div className="card-body">
                  <span className="muted small">
                    {canSave ? tl("No saved reports yet. Configure a report below and click “Save report” to reuse it anytime.") : tl("No saved reports yet. Configure a report below.")}
                  </span>
                </div>
              ) : (
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>{tl("Name")}</th>
                        <th>{tl("Data source")}</th>
                        <th>{tl("Grouping")}</th>
                        <th>{tl("Visibility")}</th>
                        <th>{tl("Created by")}</th>
                        <th />
                      </tr>
                    </thead>
                    <tbody>
                      {(savedReports ?? []).map((r) => {
                        const src = (sources ?? []).find((s) => s.key === r.dataSource);
                        const isLoaded = activeSavedId === r.id;
                        return (
                          <tr key={r.id} style={isLoaded ? { background: "var(--accent-soft)" } : undefined}>
                            <td>
                              <strong>{r.name}</strong>
                              {r.description && <div className="small muted">{r.description}</div>}
                            </td>
                            <td>
                              <Badge tone="neutral">{src ? `${tl(src.module)} · ${tl(src.label)}` : r.dataSource}</Badge>
                            </td>
                            <td>{r.groupBy ? columnLabel(src?.columns, r.groupBy) : <span className="muted">{tl("Detail rows")}</span>}</td>
                            <td>
                              <Badge tone={r.isShared ? "info" : "neutral"}>{r.isShared ? tl("Shared") : tl("Private")}</Badge>
                            </td>
                            <td className="small muted">
                              {r.createdByName ?? "—"}
                              <div>{date(r.updatedAt ?? r.createdAt)}</div>
                            </td>
                            <td className="num">
                              <div className="row gap-sm" style={{ justifyContent: "flex-end" }}>
                                <Button variant="secondary" disabled={!src} onClick={() => loadSavedReport(r)}>
                                  {tl("Load")}
                                </Button>
                                {canSave && (
                                  <Button variant="danger" busy={saveAct.busy} onClick={() => void deleteSavedReport(r)}>
                                    {tl("Delete")}
                                  </Button>
                                )}
                              </div>
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}

          {/* Query builder configuration */}
          <div className="card">
            <div className="card-head">
              <h2>{tl("Query configuration")}</h2>
              <div className="row gap-sm">
                <Button variant="ghost" onClick={resetFilters}>{tl("Reset")}</Button>
                <Button variant="secondary" busy={runLoading} onClick={() => void reloadRun()}>{tl("Refresh preview")}</Button>
              </div>
            </div>
            <div className="card-body stack">
              <div className="filters" style={{ marginBottom: 0 }}>
                <Field label="Data source" required>
                  <select aria-label={tl("Data source")} value={sourceKey} onChange={(e) => handleSourceChange(e.target.value)}>
                    {(sources ?? []).map((s) => (
                      <option key={s.key} value={s.key}>
                        {tl(s.module)} · {tl(s.label)}
                      </option>
                    ))}
                  </select>
                </Field>
                <Field label="From date">
                  <input type="date" aria-label={tl("From date")} value={from} onChange={(e) => setFrom(e.target.value)} />
                </Field>
                <Field label="To date">
                  <input type="date" aria-label={tl("To date")} value={to} onChange={(e) => setTo(e.target.value)} />
                </Field>
                <Field label="Status">
                  <select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value)}>
                    <option value="">{tl("All statuses")}</option>
                    {statusChoices.map((st) => (
                      <option key={st} value={st}>{tl(words(st))}</option>
                    ))}
                  </select>
                </Field>
                <Field label="Search" wide={false}>
                  <input
                    aria-label={tl("Search rows")}
                    placeholder={tl("Filter text…")}
                    value={search}
                    onChange={(e) => setSearch(e.target.value)}
                  />
                </Field>
                <Field label="Group by">
                  <select
                    aria-label={tl("Group by")}
                    value={groupBy}
                    onChange={(e) => {
                      setGroupBy(e.target.value);
                      setSortBy("");
                    }}
                  >
                    <option value="">{tl("No grouping (detail rows)")}</option>
                    {(currentSource?.columns ?? []).map((col) => (
                      <option key={col.key} value={col.key}>{tl(col.label)}</option>
                    ))}
                  </select>
                </Field>
                <Field label="Sort by">
                  <select aria-label={tl("Sort by")} value={sortBy} onChange={(e) => setSortBy(e.target.value)}>
                    <option value="">{tl("Default order")}</option>
                    {sortOptions.map((col) => (
                      <option key={col.key} value={col.key}>{tl(col.label)}</option>
                    ))}
                  </select>
                </Field>
                <Field label="Direction">
                  <select aria-label={tl("Sort direction")} value={sortDesc ? "desc" : "asc"} onChange={(e) => setSortDesc(e.target.value === "desc")}>
                    <option value="desc">{tl("Descending")}</option>
                    <option value="asc">{tl("Ascending")}</option>
                  </select>
                </Field>
              </div>

              {currentSource && (
                <div>
                  <div className="row gap-sm" style={{ marginBottom: 8 }}>
                    <span className="field-label">
                      {tl("Columns ({count} of {total})", { count: selectedCols.length, total: currentSource.columns.length })}
                    </span>
                    {groupBy && (
                      <span className="small muted">
                        {tl("Grouping displays the grouped column, row count, and selected numeric totals.")}
                      </span>
                    )}
                    <div className="spacer" />
                    <Button variant="ghost" onClick={selectAllColumns}>{tl("Select all")}</Button>
                  </div>
                  <div className="row wrap gap-sm">
                    {currentSource.columns.map((col) => {
                      const checked = selectedCols.includes(col.key);
                      return (
                        <label
                          key={col.key}
                          className="check small"
                          style={{
                            padding: "5px 10px",
                            borderRadius: "var(--radius-sm)",
                            border: `1px solid ${checked ? "var(--accent)" : "var(--border)"}`,
                            background: checked ? "var(--accent-soft)" : "var(--surface-2)",
                            cursor: "pointer",
                          }}
                        >
                          <input
                            type="checkbox"
                            checked={checked}
                            onChange={() => toggleColumn(col.key)}
                          />
                          <span>{tl(col.label)}</span>
                          {col.aggregatable && <span className="muted">(Σ)</span>}
                        </label>
                      );
                    })}
                  </div>
                </div>
              )}
            </div>
          </div>

          <Alert>{runError}</Alert>

          {/* Live preview */}
          <div className="card">
            <div className="card-head">
              <div>
                <h2>
                  {result ? tl(result.sourceLabel) : tl("Preview")}
                  {result?.groupBy && <span className="muted small">{" "}· {tl("grouped by {groupBy}", { groupBy: columnLabel(currentSource?.columns, result.groupBy) })}</span>}
                </h2>
                {result && (
                  <div className="small muted" style={{ marginTop: 2 }}>
                    {tl("Data freshness: generated {generatedAtUtc}", { generatedAtUtc: dateTime(result.generatedAtUtc) })}{" "}· {rich(tl("Currency: {currency}"), { currency: <span className="mono">{result.currency}</span> })}
                  </div>
                )}
              </div>
              {result && (
                <div className="row gap-sm">
                  <Badge tone="info">{tl("{rowCount} row(s)", { rowCount: result.rowCount })}</Badge>
                  {result.truncated && <Badge tone="warn">{tl("Showing first {rowCount} rows (limit 500)", { rowCount: result.rowCount })}</Badge>}
                </div>
              )}
            </div>

            {runLoading && !result ? (
              <Loading label="Running live report query…" />
            ) : !result || result.rows.length === 0 ? (
              <Empty title="No matching records found.">
                {tl("Adjust the date range, status, or search filter and try again.")}
              </Empty>
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      {result.columns.map((col) => (
                        <th key={col.key} className={col.type === "number" ? "num" : undefined}>
                          {tl(col.label)}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {result.rows.map((row, idx) => (
                      <tr key={idx}>
                        {result.columns.map((col) => (
                          <td key={col.key} className={col.type === "number" ? "num" : undefined}>
                            {formatCellValue(tl, col, row[col.key])}
                          </td>
                        ))}
                      </tr>
                    ))}
                  </tbody>
                  {hasTotals && (
                    <tfoot>
                      <tr>
                        {result.columns.map((col, i) => {
                          const total = result.totals[col.key];
                          if (total !== undefined) {
                            return (
                              <td key={col.key} className="num">
                                {formatTotalValue(col, total)}
                              </td>
                            );
                          }
                          return <td key={col.key}>{i === 0 ? tl("TOTAL") : ""}</td>;
                        })}
                      </tr>
                    </tfoot>
                  )}
                </table>
              </div>
            )}
          </div>
        </div>
      )}

      {/* Save / Update report definition modal */}
      <Modal
        title={editingId ? tl("Update saved report") : tl("Save report definition")}
        open={saveModalOpen}
        onClose={() => setSaveModalOpen(false)}
        footer={
          <>
            <Button onClick={() => setSaveModalOpen(false)}>{tl("Cancel")}</Button>
            <Button
              variant="primary"
              busy={saveAct.busy}
              disabled={!reportName.trim() || !sourceKey}
              onClick={() => void submitSave()}
            >
              {editingId ? tl("Update report") : tl("Save report")}
            </Button>
          </>
        }
      >
        <div className="stack">
          <Alert>{saveAct.error}</Alert>
          <div className="form-grid">
            <Field label="Report name" required wide>
              <input
                aria-label={tl("Report name")}
                maxLength={140}
                placeholder={tl("e.g. Monthly sales invoices by branch")}
                value={reportName}
                onChange={(e) => setReportName(e.target.value)}
              />
            </Field>
            <Field label="Description" wide>
              <textarea
                aria-label={tl("Description")}
                maxLength={500}
                placeholder={tl("Optional note explaining how this report is used")}
                value={reportDesc}
                onChange={(e) => setReportDesc(e.target.value)}
              />
            </Field>
          </div>
          <label className="check">
            <input type="checkbox" checked={isShared} onChange={(e) => setIsShared(e.target.checked)} />
            {tl("Share with other authorized users in this company")}
          </label>
          <p className="small muted" style={{ margin: 0 }}>
            {rich(tl("Saves the data source {label}, {count} selected column(s), the current filters, the grouping ({group}) and the sort order.", { count: selectedCols.length, group: groupBy ? columnLabel(currentSource?.columns, groupBy) : tl("none") }), { label: <strong>{currentSource ? tl(currentSource.label) : sourceKey}</strong> })}
          </p>
        </div>
      </Modal>
    </div>
  );
}
