"use client";
import { useState } from "react";
import { download } from "@/lib/api";
import { Alert, Button } from "./ui";
import { useT } from "@/lib/i18n";

const FORMATS = [
  { format: "csv", label: "CSV" },
  { format: "xlsx", label: "Excel" },
  { format: "pdf", label: "PDF" },
] as const;

/** Builds the download URL for one format from a report URL that may already carry a query string. */
export function exportUrl(path: string, format: string) {
  const clean = path.replace(/([?&])format=[^&]*&?/, "$1").replace(/[?&]$/, "");
  return `${clean}${clean.includes("?") ? "&" : "?"}format=${format}`;
}

/** CSV, Excel and PDF downloads of a report. The server builds all three from the same rows, so they agree. */
export function ExportButtons({ path, name, disabled }: { path: string; name: string; disabled?: boolean }) {
  const tl = useT();
  const [err, setErr] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const base = name.replace(/\.(csv|xlsx|pdf)$/i, "");
  return (
    <>
      <div className="row gap-sm" role="group" aria-label={tl("Export")}>
        {FORMATS.map((f) => (
          <Button key={f.format} disabled={disabled || busy !== null}
            onClick={() => {
              setErr(null); setBusy(f.format);
              download(exportUrl(path, f.format), `${base}.${f.format}`).catch((e) => setErr(e.message)).finally(() => setBusy(null));
            }}>
            {busy === f.format ? tl("Preparing…") : tl("Export {format}", { format: f.label })}
          </Button>
        ))}
      </div>
      {err && <Alert>{err}</Alert>}
    </>
  );
}

/** Downloads a server-generated PDF of one document (invoice, payslip). The server applies the same access rules as the screen. */
export function PdfButton({ path, name, label = "Download PDF", variant = "ghost" }: { path: string; name: string; label?: string; variant?: "secondary" | "ghost" }) {
  const tl = useT();
  const [err, setErr] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  return (
    <>
      <Button variant={variant} busy={busy} title={err ?? undefined}
        onClick={() => { setErr(null); setBusy(true); download(path, name).catch((e) => setErr(e.message)).finally(() => setBusy(false)); }}>
        {err ? tl("PDF failed — retry") : tl(label)}
      </Button>
      {err && <span className="sr-only" role="alert">{err}</span>}
    </>
  );
}
