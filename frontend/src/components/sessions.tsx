"use client";
import { dateTime } from "@/lib/format";
import type { UserSession } from "@/lib/types";
import { Badge, Button, Empty } from "./ui";

const PLATFORM: Record<string, string> = { android: "Android app", ios: "iOS app" };

/** Signed-in browsers and devices. `onEnd` is omitted where the viewer may not end individual sessions. */
export function SessionTable({ sessions, onEnd, busy }: { sessions: UserSession[]; onEnd?: (s: UserSession) => void; busy?: boolean }) {
  if (sessions.length === 0) return <Empty title="No signed-in devices." />;
  return (
    <div className="table-wrap"><table>
      <thead><tr><th>Device</th><th>Type</th><th>Signed in</th><th>Last active</th><th>Last address</th><th /></tr></thead>
      <tbody>{sessions.map((s) => (
        <tr key={s.id}>
          <td>{s.deviceName} {s.current && <Badge tone="good">This device</Badge>}</td>
          <td className="muted">{s.client === "mobile" ? `${PLATFORM[s.platform ?? ""] ?? "Mobile app"}${s.appVersion ? ` ${s.appVersion}` : ""}` : "Browser"}</td>
          <td className="muted small">{dateTime(s.createdAt)}</td>
          <td className="muted small">{dateTime(s.lastSeenAt)}</td>
          <td className="muted small mono">{s.lastIp ?? ""}</td>
          <td className="num">{onEnd && <Button variant="ghost" busy={busy} onClick={() => onEnd(s)}>{s.current ? "Sign out" : "Sign out device"}</Button>}</td>
        </tr>
      ))}</tbody>
    </table></div>
  );
}
