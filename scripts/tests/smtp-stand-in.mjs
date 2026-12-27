// Stands in for the mail server of a provider in scripts/tests/vps-deploy-test.sh. It takes mails as such a server does on port
// 587: only after STARTTLS, and only with the right user name and password. Each mail is written to a file of its own, with its
// text decoded: 1.txt, 2.txt, …
//
// Usage: node smtp-stand-in.mjs <port> <certificate> <key> <folder for the mails>, with MAIL_USER and MAIL_PASSWORD in the environment
import { readFileSync, renameSync, writeFileSync } from "node:fs";
import { createServer } from "node:net";
import path from "node:path";
import { createSecureContext, TLSSocket } from "node:tls";

const [port, certificate, key, folder] = process.argv.slice(2);
const { MAIL_USER: user, MAIL_PASSWORD: password } = process.env;
const secureContext = createSecureContext({ cert: readFileSync(certificate), key: readFileSync(key) });
const plain = (base64) => Buffer.from(base64, "base64").toString("utf8");
let mails = 0;

function save(raw) {
  const [, head, body] = /^([\s\S]*?)\r\n\r\n([\s\S]*)$/.exec(raw);
  const encoding = /^content-transfer-encoding: *(\S+)/im.exec(head)?.[1].toLowerCase();
  const text = encoding === "base64" ? plain(body)
    : encoding === "quoted-printable" ? Buffer.from(body.replace(/=\r\n/g, "").replace(/=([0-9A-F]{2})/gi, (_, hex) => String.fromCharCode(parseInt(hex, 16))), "latin1").toString("utf8")
    : body;
  const file = path.join(folder, `${++mails}.txt`);
  writeFileSync(`${file}.part`, `${head}\n\n${text}`);
  renameSync(`${file}.part`, file);
}

function talk(socket, encrypted) {
  let received = "", waitingFor = "command", signedIn = false, name = "", mail = [];
  const say = (line) => socket.write(`${line}\r\n`);
  const signIn = (givenName, givenPassword) => {
    signedIn = givenName === user && givenPassword === password;
    say(signedIn ? "235 Welcome" : "535 Wrong user name or password");
  };
  const command = (line) => {
    const [verb, ...rest] = line.split(" ");
    switch (verb.toUpperCase()) {
      case "EHLO": say("250-stand-in"); return say(encrypted ? "250 AUTH LOGIN PLAIN" : "250 STARTTLS");
      case "STARTTLS":
        say("220 Go ahead");
        socket.removeAllListeners("data");
        return talk(new TLSSocket(socket, { isServer: true, secureContext }), true);
      case "AUTH":
        if (!encrypted) return say("530 STARTTLS first");
        if (rest[0].toUpperCase() === "PLAIN") return signIn(...plain(rest[1]).split("\0").slice(1));
        name = plain(rest[1] ?? "");
        waitingFor = name ? "password" : "name";
        return say(`334 ${Buffer.from(name ? "Password:" : "Username:").toString("base64")}`);
      case "MAIL": return say(signedIn ? "250 OK" : "530 Sign in first");
      case "RCPT": return say(signedIn ? "250 OK" : "530 Sign in first");
      case "DATA":
        if (!signedIn) return say("530 Sign in first");
        waitingFor = "mail"; mail = [];
        return say("354 End with a dot");
      case "QUIT": say("221 Bye"); return socket.end();
      default: return say("250 OK");
    }
  };
  const line = (text) => {
    if (waitingFor === "mail" && text === ".") { waitingFor = "command"; save(Buffer.from(mail.join("\r\n"), "latin1").toString("utf8")); return say("250 Taken"); }
    if (waitingFor === "mail") return mail.push(text.replace(/^\.\./, "."));
    if (waitingFor === "name") { name = plain(text); waitingFor = "password"; return say(`334 ${Buffer.from("Password:").toString("base64")}`); }
    if (waitingFor === "password") { waitingFor = "command"; return signIn(name, plain(text)); }
    return command(text);
  };
  socket.on("error", () => {});
  socket.on("data", (chunk) => {
    received += chunk.toString("latin1");
    for (let end; (end = received.indexOf("\r\n")) >= 0;) { const text = received.slice(0, end); received = received.slice(end + 2); line(text); }
  });
  if (!encrypted) say("220 stand-in ESMTP");
}

createServer((socket) => talk(socket, false)).listen(Number(port), () => console.log(`listening on ${port}`));
