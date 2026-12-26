/**
 * Keeps the encrypted backup copies of a Vornlo server in this Google Drive, in a folder of its own.
 * How to set it up: docs/DEPLOYMENT.md §7, "A copy in Google Drive".
 *
 * It may touch only the files it has made itself (scope drive.file in appsscript.json), it gives no copy back, and it cannot open
 * one: the passphrase is with the server and its owner. Whoever gets hold of the address of this web app can add files here, but
 * neither read nor change the copies.
 *
 *   GET  <address>                          {"ok":true,"service":"vornlo-backup-copies","copies":12}
 *   POST <address>?name=<file>&md5=<hex>    the file in base64; a copy of more than 4 MB comes in parts, the last one last
 * Google answers every call with status 200, so an error comes as {"ok":false,"error":"..."}.
 */
const FOLDER = "Vornlo backup copies";
const KEEP = 35;  // Every copy of the last 35 days stays, the newest 35 however old they are, and for a year the first one of each month.
                  // The others go to the trash, which Google empties after 30 days.
// <backup set>.<first characters of the checksum>.tar.gpg, a part with .001-of-007 behind it
const NAME = /^(\w+\.[0-9a-f]{8}\.tar\.gpg)(?:\.(\d{3})-of-(\d{3}))?$/;

function doGet() {
  return answer_(() => ({ service: "vornlo-backup-copies", copies: copies_(folder_()).filter((c) => c.complete).length }));
}

function doPost(e) {
  return answer_(() => {
    const { name, md5 } = e.parameter;
    if (!NAME.test(name)) throw new Error("This is not the name of a backup copy.");
    const [, copy, part, parts] = NAME.exec(name);
    const lock = LockService.getScriptLock();
    lock.waitLock(60000);
    try {
      const folder = folder_();
      // The server sends a file again when it did not get the answer.
      if (!files_(folder, name).some((f) => f.md5Checksum === md5)) {
        const data = Utilities.newBlob(Utilities.base64Decode(e.postData.contents), "application/octet-stream", name);
        const file = Drive.Files.create({ name: name, parents: [folder] }, data, { fields: "id, md5Checksum" });
        if (file.md5Checksum !== md5) {
          trash_(file);
          throw new Error("The file did not arrive as it was sent.");
        }
      }
      if (part !== parts) return {};
      const copies = copies_(folder);
      if (!copies.some((c) => c.name === copy && c.complete)) throw new Error("Parts of this copy are missing.");
      return { copies: tidy_(copies) };
    } finally {
      lock.releaseLock();
    }
  });
}

/** The folder is remembered by its id, so it can be renamed and moved. When it has been deleted, a new one is made. */
function folder_() {
  if (typeof Drive === "undefined") throw new Error("appsscript.json in this script is not the one from the instructions.");
  const memory = PropertiesService.getScriptProperties(), known = memory.getProperty("folder");
  if (known) {
    try {
      if (!Drive.Files.get(known, { fields: "trashed" }).trashed) return known;
    } catch (error) {
      if (!/not found/i.test(String(error))) throw error;
    }
  }
  const made = Drive.Files.create({ name: FOLDER, mimeType: "application/vnd.google-apps.folder" }).id;
  memory.setProperty("folder", made);
  return made;
}

/** The backup files in the folder, or only those with this name. Whatever else is there is not ours to count or remove. */
function files_(folder, name) {
  const found = [], q = "'" + folder + "' in parents and trashed = false" + (name ? " and name = '" + name + "'" : "");
  let page = "";
  do {
    const list = Drive.Files.list(Object.assign({ q: q, pageSize: 1000, fields: "nextPageToken, files(id, name, md5Checksum, createdTime)" }, page && { pageToken: page }));
    found.push(...(list.files || []));
    page = list.nextPageToken || "";
  } while (page);
  return found.filter((f) => NAME.test(f.name));
}

/** The copies in the folder, the oldest first. One in parts is complete when all of them are there. */
function copies_(folder) {
  const copies = {};
  for (const file of files_(folder)) {
    const [, name, , parts] = NAME.exec(file.name);
    (copies[name] = copies[name] || { name: name, parts: Number(parts || 1), files: [] }).files.push(file);
  }
  return Object.values(copies).map((c) => Object.assign(c, {
    made: c.files[0].createdTime,
    complete: new Set(c.files.map((f) => f.name)).size === c.parts,
  })).sort((a, b) => (a.made < b.made ? -1 : 1));
}

/** When a copy has arrived: puts those that are no longer kept into the trash, and unfinished ones. Returns how many there are now. */
function tidy_(copies) {
  const before = (days) => new Date(Date.now() - days * 86400000).toISOString();
  const complete = copies.filter((c) => c.complete), recent = before(KEEP), yearAgo = before(366);
  const firstOfMonth = (c) => complete.find((x) => x.made.slice(0, 7) === c.made.slice(0, 7)) === c;
  const stay = complete.filter((c, i) => c.made >= recent || i >= complete.length - KEEP || (c.made >= yearAgo && firstOfMonth(c)));
  copies.filter((c) => !stay.includes(c)).forEach((c) => c.files.forEach(trash_));
  return stay.length;
}

function trash_(file) {
  Drive.Files.update({ trashed: true }, file.id);
}

function answer_(work) {
  let answer;
  try {
    answer = Object.assign({ ok: true }, work());
  } catch (error) {
    answer = { ok: false, error: String((error && error.message) || error) };
  }
  return ContentService.createTextOutput(JSON.stringify(answer)).setMimeType(ContentService.MimeType.JSON);
}
