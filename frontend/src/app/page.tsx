"use client";
import { useEffect } from "react";
import { useRouter } from "next/navigation";
import { useAuth } from "@/lib/auth";
import { Loading } from "@/components/ui";

export default function Home() {
  const { me, ready } = useAuth();
  const router = useRouter();
  useEffect(() => {
    if (!ready) return;
    if (!me) router.replace("/login");
    else if (me.companies.length === 1) router.replace(`/c/${me.companies[0].id}/dashboard`);
    else router.replace("/companies");
  }, [me, ready, router]);
  return <Loading />;
}
