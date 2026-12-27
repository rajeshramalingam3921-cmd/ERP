"use client";
import Link from "@/components/Link";
import { useI18n } from "@/lib/i18n";
import { usePathname } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { usePopover } from "@/lib/usePopover";
import type { NotificationSummary } from "@/lib/types";

const POLL_MS = 60_000;
/** Fired after notifications are read elsewhere on the page, so the bell refreshes at once. */
export const NOTIFICATIONS_CHANGED = "rajex:notifications-changed";
/** Fired by the bell when what it asks for every minute has changed: something new came in, or a request was decided by somebody else. */
export const NOTIFICATIONS_NEWS = "rajex:notifications-news";

/** Top-bar bell: unread count (polled every minute and on navigation) and the five latest unread notifications. */
export function NotificationBell() {
  const c = useCompany();
  const { t, reader } = useI18n();
  const pathname = usePathname();
  const [data, setData] = useState<NotificationSummary | null>(null);
  const { open, setOpen, box } = usePopover();
  const said = useRef<string | null>(null);

  useEffect(() => {
    let live = true;
    const load = () => api<NotificationSummary>(`${c.base}/notifications/summary`).then((d) => {
      if (!live) return;
      setData(d);
      const now = `${c.base} ${d.unread} ${d.openRequests} ${d.latest[0]?.id}`;
      if (said.current && said.current !== now) window.dispatchEvent(new Event(NOTIFICATIONS_NEWS));
      said.current = now;
    }).catch(() => { /* bell stays quiet when offline */ });
    void load();
    const t = window.setInterval(load, POLL_MS);
    window.addEventListener(NOTIFICATIONS_CHANGED, load);
    return () => { live = false; window.clearInterval(t); window.removeEventListener(NOTIFICATIONS_CHANGED, load); };
  }, [c.base, pathname, reader]);

  const unread = data?.unread ?? 0;
  const read = (id: string) => {
    setOpen(false);
    void api(`${c.base}/notifications/${id}/read`, { method: "POST" }).then(() => window.dispatchEvent(new Event(NOTIFICATIONS_CHANGED))).catch(() => undefined);
  };
  return (
    <div className="bell" ref={box}>
      <button className="icon-btn" aria-haspopup="true" aria-expanded={open} onClick={() => setOpen((o) => !o)}
        aria-label={unread ? t("Notifications, {count} unread", { count: unread }) : t("Notifications")}>
        <span aria-hidden>🔔</span>{unread > 0 && <span className="bell-count" aria-hidden>{unread > 99 ? "99+" : unread}</span>}
      </button>
      {open && (
        <div className="bell-panel" role="dialog" aria-label={t("Latest notifications")}>
          <div className="bell-head"><strong>{t("Notifications")}</strong><Link href={`${c.path}/notifications`} onClick={() => setOpen(false)}>{t("See all")}</Link></div>
          {!data || data.latest.length === 0 ? <p className="muted small" style={{ padding: "8px 12px" }}>{t("Nothing new.")}</p> : (
            <ul className="bell-list">
              {data.latest.map((n) => (
                <li key={n.id}>
                  <Link href={n.link ? `${c.path}/${n.link}` : `${c.path}/notifications`} onClick={() => read(n.id)}>
                    <div className="bell-title">{n.title}</div>
                    {n.body && <div className="muted small">{n.body}</div>}
                    <div className="muted small">{dateTime(n.createdAt)}</div>
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </div>
  );
}
