// Stands in for Google in the tests of the copies outside the server: runs the real deploy/backup/google-drive/Code.gs with an
// imitation of the few Google services it uses, and answers the way Google does (every answer comes through a redirect to
// script.googleusercontent.com). "Google Drive" is a folder: the files lie there under their names, those in the trash in trash/.
//
// Usage: node google-stand-in.mjs <port, or 0 for a free one> <certificate> <key> <drive folder>
// The file <drive folder>/mode makes something go wrong, as long as it is there. "full 2-3" does so only for the second and third
// request after the file was written, "full 2-" from the second one on.
//   signin      the web app was deployed for people with a Google account only
//   gone        there is no such deployment
//   full        the Google Drive has no space left
//   changed     Google Drive stores something else than it was given
//   cut         the connection breaks when Google has done its work, before the answer
import { createHash, randomBytes } from "node:crypto";
import { existsSync, mkdirSync, readFileSync, renameSync, statSync, writeFileSync } from "node:fs";
import { createServer } from "node:https";
import path from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const source = readFileSync(new URL("../../deploy/backup/google-drive/Code.gs", import.meta.url), "utf8");
const FOLDER = "application/vnd.google-apps.folder";
const signed = (buffer) => Array.from(buffer, (b) => (b > 127 ? b - 256 : b)); // Google's bytes are signed
const unsigned = (bytes) => Buffer.from(bytes.map((b) => b & 255));

/** Google Drive with the calls of the Advanced Drive Service (v3) that Code.gs uses; anything else is an error, as with Google. */
export function standInDrive({ now = () => new Date(), mode = () => "", pageSize = 3, onChange = () => {} } = {}) {
  const files = new Map();
  const wrong = (call, reason) => new Error(`API call to drive.files.${call} failed with error: ${reason}`);
  const known = (call, id) => files.get(id) ?? (() => { throw wrong(call, `File not found: ${id}.`); })();
  const pick = (file, fields = "kind, id, name, mimeType") => Object.fromEntries(fields.split(",").map((f) => f.trim()).filter((f) => f in file).map((f) => [f, file[f]]));
  const Files = {
    create({ name, parents = ["root"], mimeType = "application/octet-stream" }, media, { fields } = {}) {
      if (mode() === "full") throw wrong("create", "The user's Drive storage quota has been exceeded.");
      if (parents[0] !== "root") known("create", parents[0]);
      const file = { kind: "drive#file", id: randomBytes(12).toString("hex"), name, parents, mimeType, trashed: false, createdTime: now().toISOString() };
      if (media) {
        file.data = unsigned(media.getBytes());
        if (file.data.length > 5 * 1024 * 1024) throw wrong("create", "Request Too Large");
        if (mode() === "changed") file.data[0] ^= 1;
        file.md5Checksum = createHash("md5").update(file.data).digest("hex");
      }
      files.set(file.id, file);
      onChange(file);
      return pick(file, fields);
    },
    get: (id, { fields } = {}) => pick(known("get", id), fields),
    list({ q, pageSize: wanted = 100, fields, pageToken = "0", ...other }) {
      const query = /^'(\w+)' in parents and trashed = false(?: and name = '([\w.-]+)')?$/.exec(q);
      if (!query || Object.keys(other).length || !/^\d+$/.test(pageToken)) throw wrong("list", "Invalid Value");
      const found = [...files.values()].reverse().filter((f) => f.parents.includes(query[1]) && !f.trashed && (!query[2] || f.name === query[2]));
      const from = Number(pageToken), to = from + Math.min(wanted, pageSize); // Google, too, may give fewer than it was asked for
      const wantedFields = /files\(([^)]*)\)/.exec(fields)[1];
      return { files: found.slice(from, to).map((f) => pick(f, wantedFields)), ...(to < found.length && fields.includes("nextPageToken") ? { nextPageToken: String(to) } : {}) };
    },
    update(changes, id) {
      const file = Object.assign(known("update", id), changes);
      onChange(file);
      return pick(file);
    },
  };
  return { Files, files };
}

/** The script as Google runs it: a fresh start for every request; only its properties and the files stay. */
export function standInScript({ now = () => new Date(), drive = standInDrive({ now }), withDrive = true } = {}) {
  const properties = new Map();
  let locked = false;
  return function run(handler, parameter = {}, contents) {
    class Clock extends Date { constructor(...a) { super(...(a.length ? a : [now()])); } static now() { return now().getTime(); } }
    const context = vm.createContext({
      Date: Clock,
      Utilities: {
        base64Decode: (text) => signed(Buffer.from(text, "base64")),
        newBlob: (bytes, type, name) => ({ getBytes: () => bytes, getContentType: () => type, getName: () => name }),
      },
      PropertiesService: { getScriptProperties: () => ({ getProperty: (key) => properties.get(key) ?? null, setProperty: (key, value) => void properties.set(key, String(value)) }) },
      LockService: { getScriptLock: () => ({ waitLock: () => { if (locked) throw new Error("Lock timeout: another process was holding the lock for too long."); locked = true; }, releaseLock: () => { locked = false; } }) },
      ContentService: { MimeType: { JSON: "JSON" }, createTextOutput: (text) => ({ text, setMimeType() { return this; } }) },
      ...(withDrive ? { Drive: { Files: drive.Files } } : {}),
    });
    vm.runInContext(source, context);
    context.e = { parameter, queryString: new URLSearchParams(parameter).toString(), ...(contents === undefined ? {} : { postData: { contents, type: "text/plain", length: contents.length } }) };
    const answer = vm.runInContext(`${handler}(e)`, context).text;
    if (locked) throw new Error("The script has not released its lock.");
    return answer;
  };
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [port, certificate, key, folder] = process.argv.slice(2);
  const file = (name) => path.join(folder, name);
  let mode = "", written = 0, count = 0;
  function nextRequest() {
    const since = existsSync(file("mode")) ? statSync(file("mode")).mtimeMs : 0;
    count = since === written ? count + 1 : 1;
    written = since;
    const [, what, from = 1, to] = /^(\w+)(?: (\d+)-(\d*))?$/.exec(since ? readFileSync(file("mode"), "utf8").trim() : "") ?? [];
    mode = what && count >= Number(from) && count <= Number(to || Infinity) ? what : "";
  }
  mkdirSync(file("trash"), { recursive: true });
  const drive = standInDrive({
    mode: () => mode,
    onChange(changed) {
      if (!changed.data) return;
      if (changed.trashed) { if (existsSync(file(changed.name))) renameSync(file(changed.name), file(`trash/${changed.name}`)); }
      else { writeFileSync(file(`.${changed.name}`), changed.data); renameSync(file(`.${changed.name}`), file(changed.name)); }
    },
  });
  const run = standInScript({ drive });
  const answers = new Map();
  const page = (response, status, text) => response.writeHead(status, { "content-type": "text/html" }).end(`<!DOCTYPE html><html><body>${text}</body></html>`);
  const server = createServer({ cert: readFileSync(certificate), key: readFileSync(key) }, (request, response) => {
    const url = new URL(request.url, `https://${request.headers.host}`), chunks = [];
    request.on("data", (chunk) => chunks.push(chunk)).on("end", () => {
      const go = (to) => response.writeHead(302, { location: to }).end();
      if (url.hostname === "accounts.google.com") return page(response, 200, "Sign in - Google Accounts");
      if (url.hostname === "script.googleusercontent.com" && request.method === "GET" && answers.has(url.searchParams.get("user_content_key"))) {
        return response.writeHead(200, { "content-type": "application/json; charset=utf-8" }).end(answers.get(url.searchParams.get("user_content_key")));
      }
      nextRequest();
      if (url.hostname !== "script.google.com" || !/^\/macros\/s\/[\w-]+\/exec$/.test(url.pathname) || mode === "gone") return page(response, 404, "Sorry, unable to open the file at this time.");
      if (mode === "signin") return go(`https://accounts.google.com/v3/signin/identifier?continue=${encodeURIComponent(url)}`);
      const parameter = Object.fromEntries(url.searchParams), ticket = randomBytes(16).toString("hex");
      answers.set(ticket, request.method === "POST" ? run("doPost", parameter, Buffer.concat(chunks).toString()) : run("doGet", parameter));
      if (mode === "cut") return request.socket.destroy();
      return go(`https://script.googleusercontent.com/macros/echo?user_content_key=${ticket}&lib=stand-in`);
    });
  }).listen(Number(port), () => console.log(`Stand-in for Google on port ${server.address().port}`));
}
