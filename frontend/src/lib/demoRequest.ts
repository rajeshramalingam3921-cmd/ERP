/**
 * Request a Demo integration point for VORNLO Manufacturing Technologies.
 *
 * Backend audit note:
 * The existing ASP.NET Core API exposes authenticated tenant-scoped CRM leads
 * (`POST /api/v1/companies/{companyId}/crm/leads`) and anonymous auth/reset routes,
 * but does not yet define a public unauthenticated demo-request intake endpoint.
 *
 * To connect a live backend or CRM webhook without changing this UI:
 * 1. Implement `POST /api/v1/public/demo-requests` (rate-limited, spam-protected,
 *    storing leads or routing to an inbox/CRM) OR provision a CRM webhook URL.
 * 2. Set `NEXT_PUBLIC_DEMO_API_URL` (for example `/api/v1/public/demo-requests`).
 *
 * Expected JSON request body:
 * {
 *   fullName: string,
 *   workEmail: string,
 *   companyName: string,
 *   focusArea: string,
 *   notes?: string,
 *   source: "vornlo-landing" | "vornlo-login-demo",
 *   submittedAt: string (ISO-8601)
 * }
 */
import { say } from "./language";

export type DemoRequestPayload = {
  fullName: string;
  workEmail: string;
  companyName: string;
  focusArea: string;
  notes?: string;
  source: "vornlo-landing" | "vornlo-login-demo";
};

export type DemoRequestOutcome =
  | { status: "submitted"; message: string }
  | { status: "unconfigured"; message: string; mailtoHref: string }
  | { status: "error"; message: string };

/** Every fixed text a visitor can get back; the page translates them. */
const DEMO_MESSAGES = {
  email: "Please enter a valid work email address.",
  name: "Please enter your name.",
  byEmail: "Your request has not been sent yet. The link below opens an email with your details, ready to send to us.",
  received: "Thank you. Your VORNLO Manufacturing ERP demo request has been received and our team will follow up shortly.",
  offline: "Could not reach the demo request service. Please try again shortly.",
};

const DEMO_ENDPOINT = process.env.NEXT_PUBLIC_DEMO_API_URL?.trim() || null;
const DEMO_CONTACT_EMAIL = process.env.NEXT_PUBLIC_DEMO_EMAIL?.trim() || "sales@vornloerp.com";

export function buildDemoMailto(payload: DemoRequestPayload): string {
  const subject = encodeURIComponent(`VORNLO Manufacturing ERP Demo Request — ${payload.companyName || payload.fullName}`);
  const lines = [
    `Name: ${payload.fullName}`,
    `Work email: ${payload.workEmail}`,
    `Company: ${payload.companyName}`,
    `Primary interest: ${payload.focusArea}`,
    payload.notes ? `Notes: ${payload.notes}` : null,
  ].filter(Boolean);
  const body = encodeURIComponent(lines.join("\n"));
  return `mailto:${DEMO_CONTACT_EMAIL}?subject=${subject}&body=${body}`;
}

export async function submitDemoRequest(payload: DemoRequestPayload): Promise<DemoRequestOutcome> {
  const email = payload.workEmail.trim();
  if (!email || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) {
    return { status: "error", message: DEMO_MESSAGES.email };
  }
  if (!payload.fullName.trim()) {
    return { status: "error", message: DEMO_MESSAGES.name };
  }

  const normalized: DemoRequestPayload = {
    fullName: payload.fullName.trim(),
    workEmail: email,
    companyName: payload.companyName.trim(),
    focusArea: payload.focusArea.trim() || "Manufacturing ERP",
    notes: payload.notes?.trim() || undefined,
    source: payload.source,
  };

  if (!DEMO_ENDPOINT) {
    return {
      status: "unconfigured",
      message: DEMO_MESSAGES.byEmail,
      mailtoHref: buildDemoMailto(normalized),
    };
  }

  try {
    const res = await fetch(DEMO_ENDPOINT, {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({ ...normalized, submittedAt: new Date().toISOString() }),
    });
    if (!res.ok) {
      let detail = say("Request failed ({status}).", { status: res.status });
      try {
        const body = (await res.json()) as { title?: string; message?: string };
        detail = body.title ?? body.message ?? detail;
      } catch {
        /* non-JSON response */
      }
      return { status: "error", message: detail };
    }
    return {
      status: "submitted",
      message: DEMO_MESSAGES.received,
    };
  } catch {
    return { status: "error", message: DEMO_MESSAGES.offline };
  }
}
