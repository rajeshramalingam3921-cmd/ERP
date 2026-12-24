"use client";
import { dateTime } from "@/lib/format";
import type { UserSession } from "@/lib/types";
import { Badge, Button, Empty } from "./ui";
import { useT } from "@/lib/i18n";

const PLATFORM: Record<string, string> = { android: "Android app", ios: "iOS app", other: "Mobile app" };

/** Signed-in browsers and devices. `onEnd` is omitted where the viewer may not end individual sessions. */
export function SessionTable({ sessions, onEnd, busy }: { sessions: UserSession[]; onEnd?: (s: UserSession) => void; busy?: boolean }) {
  const tl = useT();
  if (sessions.length === 0) return <Empty title="No signed-in devices." />;
  return (
    <div className="table-wrap"><table>
      <thead><tr><th>{tl("Device")}</th><th>{tl("Type")}</th><th>{tl("Signed in")}</th><th>{tl("Last active")}</th><th>{tl("Last address")}</th><th /></tr></thead>
      <tbody>{sessions.map((s) => (
        <tr key={s.id}>
          <td>{s.deviceName} {s.current && <Badge tone="good">{tl("This device")}</Badge>}</td>
          <td className="muted">{s.client === "mobile" ? `${tl(PLATFORM[s.platform ?? ""] ?? PLATFORM.other)}${s.appVersion ? ` ${s.appVersion}` : ""}` : tl("Browser")}</td>
          <td className="muted small">{dateTime(s.createdAt)}</td>
          <td className="muted small">{dateTime(s.lastSeenAt)}</td>
          <td className="muted small mono">{s.lastIp ?? ""}</td>
          <td className="num">{onEnd && <Button variant="ghost" busy={busy} onClick={() => onEnd(s)}>{s.current ? tl("Sign out") : tl("Sign out device")}</Button>}</td>
        </tr>
      ))}</tbody>
    </table></div>
  );
}
