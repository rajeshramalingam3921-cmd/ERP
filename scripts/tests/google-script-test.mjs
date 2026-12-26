// Tests of deploy/backup/google-drive/Code.gs, the script in the owner's Google account that keeps the backup copies.
// Usage: node --test scripts/tests/google-script-test.mjs
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { test } from "node:test";
import { standInDrive, standInScript } from "./google-stand-in.mjs";

const DAY = 86400000;
const stamp = (time) => time.toISOString().replace(/[-:]|\.\d+/g, "");
const md5 = (data) => createHash("md5").update(data).digest("hex");

function google({ start = "2026-01-10T20:31:00Z", ...options } = {}) {
  let time = new Date(start), mode = "";
  const now = () => time, drive = standInDrive({ now, mode: () => mode });
  const run = standInScript({ now, drive, ...options });
  const call = (...request) => JSON.parse(run(...request));
  const post = (name, data = `content of ${name}`, sum = md5(data)) => call("doPost", { name, md5: sum }, Buffer.from(data).toString("base64"));
  return {
    drive, post,
    get: () => call("doGet"),
    /** One copy, in parts or whole; all parts but those in `without`. The last answer. */
    copy(parts = 1, { id = "0a1b2c3d", without = [] } = {}) {
      const name = `rajex_${stamp(time)}.${id}.tar.gpg`;
      let answer;
      for (let i = 1; i <= parts; i++) {
        if (!without.includes(i)) answer = post(parts === 1 ? name : `${name}.${String(i).padStart(3, "0")}-of-${String(parts).padStart(3, "0")}`);
      }
      return answer;
    },
    later: (days) => { time = new Date(time.getTime() + days * DAY); },
    set: (value) => { mode = value; },
    names: ({ trashed = false } = {}) => [...drive.files.values()].filter((f) => f.data && f.trashed === trashed).map((f) => f.name),
    folders: () => [...drive.files.values()].filter((f) => !f.data),
  };
}

test("tells the server that it is there, and makes its folder once", () => {
  const g = google();
  assert.deepEqual(g.get(), { ok: true, service: "vornlo-backup-copies", copies: 0 });
  assert.deepEqual(g.copy(), { ok: true, copies: 1 });
  assert.equal(g.get().copies, 1);
  assert.deepEqual(g.folders().map((f) => f.name), ["Vornlo backup copies"]);
});

test("stores exactly what was sent", () => {
  const g = google(), data = Buffer.from(Array.from({ length: 1024 }, (_, i) => i % 256)), name = "rajex_20260110T203100Z.0a1b2c3d.tar.gpg";
  assert.deepEqual(g.post(name, data), { ok: true, copies: 1 });
  assert.ok([...g.drive.files.values()].find((f) => f.name === name).data.equals(data));
});

test("a file that is sent again is not stored twice", () => {
  const g = google();
  g.copy();
  assert.deepEqual(g.copy(), { ok: true, copies: 1 });
  assert.equal(g.names().length, 1);
});

test("refuses what is no backup copy, and what arrived changed", () => {
  const g = google();
  for (const name of [undefined, "", "notes.txt", "../rajex_20260110T203100Z.0a1b2c3d.tar.gpg", "x' or name = 'y.0a1b2c3d.tar.gpg", "rajex_20260110T203100Z.0a1b2c3d.tar.gpg.1-of-2"]) {
    assert.match(g.post(name).error, /not the name of a backup copy/, String(name));
  }
  assert.match(g.post("rajex_20260110T203100Z.0a1b2c3d.tar.gpg", "one", md5("another")).error, /did not arrive as it was sent/);
  g.set("changed");
  assert.match(g.copy().error, /did not arrive as it was sent/);
  assert.deepEqual(g.names(), []);
});

test("a copy in parts counts when all of them are there", () => {
  const g = google();
  assert.match(g.copy(3, { without: [2] }).error, /Parts of this copy are missing/);
  assert.equal(g.get().copies, 0);
  assert.deepEqual(g.copy(3), { ok: true, copies: 1 });
  assert.equal(g.names().length, 3);
});

test("an unfinished copy goes when a newer one is complete, and never a complete one for it", () => {
  const g = google();
  g.copy(3);
  g.later(1);
  g.copy(3, { without: [3] });
  assert.equal(g.get().copies, 1);
  assert.equal(g.names().length, 5);
  g.later(1);
  assert.deepEqual(g.copy(3), { ok: true, copies: 2 });
  assert.equal(g.names().length, 6);
  assert.equal(g.names({ trashed: true }).length, 2);
});

test("keeps 35 days, then the first copy of each month for a year", () => {
  const g = google({ start: "2025-01-01T20:31:00Z" });
  for (let day = 0; day < 500; day++) {
    if (day) g.later(1);
    assert.ok(g.copy(day % 7 === 3 ? 2 : 1).ok);
  }
  // The last day is 2026-05-15.
  const days = [...new Set(g.names().map((n) => n.slice(6, 14)))].sort();
  const monthly = days.filter((d) => d < "20260410");
  assert.deepEqual(monthly, ["20250601", "20250701", "20250801", "20250901", "20251001", "20251101", "20251201", "20260101", "20260201", "20260301", "20260401"]);
  assert.equal(days.length - monthly.length, 36); // today and the 35 days before
  assert.equal(g.get().copies, days.length);
});

test("a new server after a long time does not push the old copies out", () => {
  const g = google({ start: "2025-01-05T20:31:00Z" });
  for (let day = 0; day < 40; day++) { g.copy(); g.later(1); }
  const before = g.names();
  g.later(700);
  assert.deepEqual(g.copy(), { ok: true, copies: 35 });
  assert.deepEqual(g.names().slice(0, 34), before.slice(-34));
  for (let day = 0; day < 34; day++) { g.later(1); g.copy(); }
  assert.equal(g.names().filter((n) => before.includes(n)).length, 0); // then they go, one by one
  assert.equal(g.get().copies, 35);
});

test("more than 35 copies in 35 days all stay", () => {
  const g = google();
  for (let i = 0; i < 50; i++) { g.copy(); g.later(0.5); }
  assert.equal(g.get().copies, 50);
});

test("leaves other files in the folder alone", () => {
  const g = google();
  g.copy();
  const folder = g.folders()[0].id;
  g.drive.Files.create({ name: "my notes.txt", parents: [folder] }, { getBytes: () => [1] });
  for (let i = 0; i < 80; i++) { g.later(10); g.copy(); }
  assert.ok(g.names().includes("my notes.txt"));
  assert.ok(g.names({ trashed: true }).length > 0);
  assert.equal(g.get().copies, g.names().length - 1);
});

test("finds its folder when it was renamed, and makes a new one when it was deleted", () => {
  const g = google();
  g.copy();
  g.folders()[0].name = "ERP";
  g.later(1);
  assert.equal(g.copy().copies, 2);
  g.folders()[0].trashed = true;
  g.later(1);
  assert.equal(g.copy().copies, 1);
  assert.equal(g.folders().length, 2);
  g.drive.files.delete(g.folders()[1].id);
  g.later(1);
  assert.equal(g.copy().copies, 1);
});

test("passes on what is wrong", () => {
  const g = google();
  g.get();
  g.set("full");
  assert.match(g.copy().error, /storage quota has been exceeded/);
  assert.match(google({ withDrive: false }).get().error, /appsscript\.json/);
});
