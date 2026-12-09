import { redirect } from "next/navigation";

export default async function CompanyIndex({ params }: { params: Promise<{ companyId: string }> }) {
  const { companyId } = await params;
  redirect(`/c/${companyId}/dashboard`);
}
