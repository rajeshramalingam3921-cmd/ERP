"use client";
import { useState } from "react";
import { Badge, Field } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Level = "S1" | "S2" | "S3" | "S4" | "G1" | "G2" | "G3";
type Aql = "0.10" | "0.25" | "0.40" | "0.65" | "1.0" | "1.5" | "2.5" | "4.0" | "6.5";
type Letter = "A" | "B" | "C" | "D" | "E" | "F" | "G" | "H" | "J" | "K" | "L" | "M" | "N" | "P" | "Q" | "R";

const LETTERS: readonly Letter[] = ["A", "B", "C", "D", "E", "F", "G", "H", "J", "K", "L", "M", "N", "P", "Q", "R"];

// ISO 2859-1 / ANSI Z1.4 Table 1: Lot size upper bound -> code letter per inspection level
const LOT_TABLE: readonly { max: number; S1: Letter; S2: Letter; S3: Letter; S4: Letter; G1: Letter; G2: Letter; G3: Letter }[] = [
  { max: 8, S1: "A", S2: "A", S3: "A", S4: "A", G1: "A", G2: "A", G3: "B" },
  { max: 15, S1: "A", S2: "A", S3: "A", S4: "A", G1: "A", G2: "B", G3: "C" },
  { max: 25, S1: "A", S2: "A", S3: "B", S4: "B", G1: "B", G2: "C", G3: "D" },
  { max: 50, S1: "A", S2: "B", S3: "B", S4: "C", G1: "C", G2: "D", G3: "E" },
  { max: 90, S1: "B", S2: "B", S3: "C", S4: "C", G1: "C", G2: "E", G3: "F" },
  { max: 150, S1: "B", S2: "B", S3: "C", S4: "D", G1: "D", G2: "F", G3: "G" },
  { max: 280, S1: "B", S2: "C", S3: "D", S4: "E", G1: "E", G2: "G", G3: "H" },
  { max: 500, S1: "B", S2: "C", S3: "D", S4: "E", G1: "F", G2: "H", G3: "J" },
  { max: 1200, S1: "C", S2: "C", S3: "E", S4: "F", G1: "G", G2: "J", G3: "K" },
  { max: 3200, S1: "C", S2: "D", S3: "E", S4: "G", G1: "H", G2: "K", G3: "L" },
  { max: 10000, S1: "C", S2: "D", S3: "F", S4: "G", G1: "J", G2: "L", G3: "M" },
  { max: 35000, S1: "C", S2: "D", S3: "F", S4: "H", G1: "K", G2: "M", G3: "N" },
  { max: 150000, S1: "D", S2: "E", S3: "G", S4: "J", G1: "L", G2: "N", G3: "P" },
  { max: 500000, S1: "D", S2: "E", S3: "G", S4: "J", G1: "M", G2: "P", G3: "Q" },
  { max: Number.POSITIVE_INFINITY, S1: "D", S2: "E", S3: "H", S4: "K", G1: "N", G2: "Q", G3: "R" },
];

const SAMPLE_SIZE: Record<Letter, number> = {
  A: 2, B: 3, C: 5, D: 8, E: 13, F: 20, G: 32, H: 50, J: 80, K: 125, L: 200, M: 315, N: 500, P: 800, Q: 1250, R: 2000,
};

// ISO 2859-1 Table 2-A (Single sampling, Normal inspection): [Ac, Re] or "down"/"up" arrow per standard
type Cell = readonly [number, number] | "down" | "up";
const AQL_TABLE: Record<Aql, Record<Letter, Cell>> = {
  "0.10": { A: "down", B: "down", C: "down", D: "down", E: "down", F: "down", G: "down", H: "down", J: "down", K: [0, 1], L: "up", M: "down", N: [1, 2], P: [2, 3], Q: [3, 4], R: [5, 6] },
  "0.25": { A: "down", B: "down", C: "down", D: "down", E: "down", F: "down", G: "down", H: [0, 1], J: "up", K: "down", L: [1, 2], M: [2, 3], N: [3, 4], P: [5, 6], Q: [7, 8], R: [10, 11] },
  "0.40": { A: "down", B: "down", C: "down", D: "down", E: "down", F: "down", G: [0, 1], H: "up", J: "down", K: [1, 2], L: [2, 3], M: [3, 4], N: [5, 6], P: [7, 8], Q: [10, 11], R: [14, 15] },
  "0.65": { A: "down", B: "down", C: "down", D: "down", E: "down", F: [0, 1], G: "up", H: "down", J: [1, 2], K: [2, 3], L: [3, 4], M: [5, 6], N: [7, 8], P: [10, 11], Q: [14, 15], R: [21, 22] },
  "1.0":  { A: "down", B: "down", C: "down", D: "down", E: [0, 1], F: "up", G: "down", H: [1, 2], J: [2, 3], K: [3, 4], L: [5, 6], M: [7, 8], N: [10, 11], P: [14, 15], Q: [21, 22], R: "up" },
  "1.5":  { A: "down", B: "down", C: "down", D: [0, 1], E: "up", F: "down", G: [1, 2], H: [2, 3], J: [3, 4], K: [5, 6], L: [7, 8], M: [10, 11], N: [14, 15], P: [21, 22], Q: "up", R: "up" },
  "2.5":  { A: "down", B: "down", C: [0, 1], D: "up", E: "down", F: [1, 2], G: [2, 3], H: [3, 4], J: [5, 6], K: [7, 8], L: [10, 11], M: [14, 15], N: [21, 22], P: "up", Q: "up", R: "up" },
  "4.0":  { A: "down", B: [0, 1], C: "up", D: "down", E: [1, 2], F: [2, 3], G: [3, 4], H: [5, 6], J: [7, 8], K: [10, 11], L: [14, 15], M: [21, 22], N: "up", P: "up", Q: "up", R: "up" },
  "6.5":  { A: [0, 1], B: "up", C: "down", D: [1, 2], E: [2, 3], F: [3, 4], G: [5, 6], H: [7, 8], J: [10, 11], K: [14, 15], L: [21, 22], M: "up", N: "up", P: "up", R: "up", Q: "up" },
};

export function resolveIso2859(lotSize: number, level: Level, aql: Aql) {
  const nLot = Math.max(1, Math.floor(lotSize));
  const row = LOT_TABLE.find((r) => nLot <= r.max) ?? LOT_TABLE[LOT_TABLE.length - 1];
  const initialLetter = row[level];
  let idx = LETTERS.indexOf(initialLetter);
  let cell = AQL_TABLE[aql][LETTERS[idx]];
  while (cell === "down" && idx < LETTERS.length - 1) {
    idx++;
    cell = AQL_TABLE[aql][LETTERS[idx]];
  }
  while (cell === "up" && idx > 0) {
    idx--;
    cell = AQL_TABLE[aql][LETTERS[idx]];
  }
  const effectiveLetter = LETTERS[idx];
  const rawSample = SAMPLE_SIZE[effectiveLetter];
  const sampleSize = Math.min(nLot, rawSample);
  const [accept, reject] = Array.isArray(cell) ? cell : [0, 1];
  return { initialLetter, effectiveLetter, sampleSize, fullInspection: rawSample >= nLot, accept, reject };
}

export function AqlCalculator() {
  const tl = useT();
  const [lotSize, setLotSize] = useState("500");
  const [level, setLevel] = useState<Level>("G2");
  const [aql, setAql] = useState<Aql>("1.5");
  const [defects, setDefects] = useState("");

  const nLot = Math.max(1, Math.floor(Number(lotSize) || 1));
  const res = resolveIso2859(nLot, level, aql);
  const obs = defects.trim() === "" ? null : Math.max(0, Math.floor(Number(defects) || 0));
  const verdict = obs === null ? null : obs <= res.accept ? "accept" : "reject";

  return (
    <div className="card">
      <div className="card-head">
        <div>
          <h3>{tl("ISO 2859-1 / ANSI Z1.4 AQL sampling calculator")}</h3>
          <div className="muted small">{tl("Single sampling plan (normal inspection) — enter lot size, inspection level, and AQL to compute sample size and accept/reject limits.")}</div>
        </div>
      </div>
      <div className="card-body stack">
        <div className="grid grid-4">
          <Field label="Lot size">
            <input type="number" min={1} max={1000000} value={lotSize} onChange={(e) => setLotSize(e.target.value)} />
          </Field>
          <Field label="Inspection level">
            <select value={level} onChange={(e) => setLevel(e.target.value as Level)}>
              <option value="G1">{tl("General I (Reduced)")}</option>
              <option value="G2">{tl("General II (Standard)")}</option>
              <option value="G3">{tl("General III (Tightened)")}</option>
              <option value="S1">{tl("Special S-1")}</option>
              <option value="S2">{tl("Special S-2")}</option>
              <option value="S3">{tl("Special S-3")}</option>
              <option value="S4">{tl("Special S-4")}</option>
            </select>
          </Field>
          <Field label="AQL (%)">
            <select value={aql} onChange={(e) => setAql(e.target.value as Aql)}>
              {(Object.keys(AQL_TABLE) as Aql[]).map((k) => <option key={k} value={k}>{k}%</option>)}
            </select>
          </Field>
          <Field label="Observed defects (optional)">
            <input type="number" min={0} value={defects} onChange={(e) => setDefects(e.target.value)} placeholder="0" />
          </Field>
        </div>

        <div className="grid grid-4">
          <div className="card stat">
            <div className="stat-label">{tl("Code letter")}</div>
            <div className="stat-value mono">
              {res.effectiveLetter}
              {res.effectiveLetter !== res.initialLetter && <span className="muted small"> ({res.initialLetter} → {res.effectiveLetter})</span>}
            </div>
          </div>
          <div className="card stat">
            <div className="stat-label">{tl("Sample size (n)")}</div>
            <div className="stat-value">
              {res.sampleSize}
              {res.fullInspection && <span className="muted small"> ({tl("100% inspection")})</span>}
            </div>
          </div>
          <div className="card stat">
            <div className="stat-label">{tl("Accept ≤ (Ac)")}</div>
            <div className="stat-value"><Badge tone="good">{res.accept}</Badge></div>
          </div>
          <div className="card stat">
            <div className="stat-label">{tl("Reject ≥ (Re)")}</div>
            <div className="stat-value"><Badge tone="bad">{res.reject}</Badge></div>
          </div>
        </div>

        {verdict && (
          <div>
            <Badge tone={verdict === "accept" ? "good" : "bad"}>
              {verdict === "accept"
                ? tl("Accept lot ({d} defects ≤ Ac {ac})", { d: obs!, ac: res.accept })
                : tl("Reject lot ({d} defects ≥ Re {re})", { d: obs!, re: res.reject })}
            </Badge>
          </div>
        )}
      </div>
    </div>
  );
}
