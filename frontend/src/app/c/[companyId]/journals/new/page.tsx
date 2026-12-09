"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { Alert, PageHeader } from "@/components/ui";
import { JournalForm } from "@/components/JournalForm";

export default function NewJournal() {
  const c = useCompany();
  const router = useRouter();
  if (!c.has("journal.create")) return <Alert>You do not have permission to create journals.</Alert>;
  return (
    <>
      <PageHeader title="New journal" subtitle="Double-entry: total debits must equal total credits." />
      <JournalForm onSaved={(j) => router.replace(`${c.path}/journals/${j.id}`)} />
    </>
  );
}
