"use client";
import { createContext, useCallback, useContext, useEffect, useMemo, useState } from "react";

/**
 * Screen languages. English is the source text: every other language is a catalogue in src/locales/<code>.json that maps the
 * English text to its translation. Anything not in a catalogue is shown in English, so a page is never blank or broken.
 * Translations are machine-assisted and should be reviewed by a native speaker before relying on them for formal documents.
 * The API's own messages (validation errors and the like) are still in English.
 */
export type Language = { code: string; english: string; native: string; dir: "ltr" | "rtl"; locale: string; font?: string };

export const LANGUAGES: Language[] = [
  { code: "en", english: "English", native: "English", dir: "ltr", locale: "en-IN" },
  { code: "hi", english: "Hindi", native: "हिन्दी", dir: "ltr", locale: "hi-IN", font: "Noto Sans Devanagari" },
  { code: "ta", english: "Tamil", native: "தமிழ்", dir: "ltr", locale: "ta-IN", font: "Noto Sans Tamil" },
  { code: "te", english: "Telugu", native: "తెలుగు", dir: "ltr", locale: "te-IN", font: "Noto Sans Telugu" },
  { code: "kn", english: "Kannada", native: "ಕನ್ನಡ", dir: "ltr", locale: "kn-IN", font: "Noto Sans Kannada" },
  { code: "ml", english: "Malayalam", native: "മലയാളം", dir: "ltr", locale: "ml-IN", font: "Noto Sans Malayalam" },
  { code: "mr", english: "Marathi", native: "मराठी", dir: "ltr", locale: "mr-IN", font: "Noto Sans Devanagari" },
  { code: "gu", english: "Gujarati", native: "ગુજરાતી", dir: "ltr", locale: "gu-IN", font: "Noto Sans Gujarati" },
  { code: "bn", english: "Bengali", native: "বাংলা", dir: "ltr", locale: "bn-IN", font: "Noto Sans Bengali" },
  { code: "ar", english: "Arabic", native: "العربية", dir: "rtl", locale: "ar", font: "Noto Sans Arabic" },
  { code: "es", english: "Spanish", native: "Español", dir: "ltr", locale: "es" },
  { code: "fr", english: "French", native: "Français", dir: "ltr", locale: "fr" },
  { code: "de", english: "German", native: "Deutsch", dir: "ltr", locale: "de" },
  { code: "zh", english: "Chinese (Simplified)", native: "简体中文", dir: "ltr", locale: "zh-CN", font: "Noto Sans SC" },
];
export const LANGUAGE_CODES = LANGUAGES.map((l) => l.code);
const STORAGE_KEY = "vornlo-lang";

export const languageOf = (code: string | null | undefined): Language => LANGUAGES.find((l) => l.code === code) ?? LANGUAGES[0];

type Vars = Record<string, string | number>;
type Ctx = {
  lang: Language;
  /** Translates English source text; `{name}` placeholders are filled from `vars`. */
  t: (text: string, vars?: Vars) => string;
  /** The user's own choice on this device; null goes back to the company default. */
  setUserLanguage: (code: string | null) => void;
  /** The company's default language (Administration → Localization), used when the user has not chosen one. */
  setCompanyLanguage: (code: string | null) => void;
  userChoice: string | null;
};

const fill = (s: string, vars?: Vars) => (vars ? s.replace(/\{(\w+)\}/g, (m, k: string) => (k in vars ? String(vars[k]) : m)) : s);
const I18nContext = createContext<Ctx>({
  lang: LANGUAGES[0], t: fill, setUserLanguage: () => {}, setCompanyLanguage: () => {}, userChoice: null,
});

async function loadCatalog(code: string): Promise<Record<string, string>> {
  if (code === "en") return {};
  const m = await import(`../locales/${code}.json`);
  return (m.default ?? m) as Record<string, string>;
}

function applyFont(l: Language) {
  if (!l.font) return;
  const id = `font-${l.font.replace(/\W/g, "")}`;
  if (document.getElementById(id)) return;
  const link = document.createElement("link");
  link.id = id; link.rel = "stylesheet";
  link.href = `https://fonts.googleapis.com/css2?family=${encodeURIComponent(l.font).replace(/%20/g, "+")}:wght@400;500;600;700&display=swap`;
  document.head.appendChild(link);
}

export function I18nProvider({ children }: { children: React.ReactNode }) {
  const [userChoice, setUserChoice] = useState<string | null>(null);
  const [companyLang, setCompanyLang] = useState<string | null>(null);
  const [catalog, setCatalog] = useState<{ code: string; messages: Record<string, string> }>({ code: "en", messages: {} });

  useEffect(() => {
    try { const v = localStorage.getItem(STORAGE_KEY); if (v && LANGUAGE_CODES.includes(v)) setUserChoice(v); } catch { /* storage blocked */ }
  }, []);

  const code = userChoice ?? companyLang ?? "en";
  const lang = languageOf(code);

  useEffect(() => {
    let live = true;
    loadCatalog(lang.code).then((messages) => { if (live) setCatalog({ code: lang.code, messages }); })
      .catch(() => { if (live) setCatalog({ code: "en", messages: {} }); });
    document.documentElement.lang = lang.locale;
    document.documentElement.dir = lang.dir;
    document.documentElement.style.setProperty("--font-script", lang.font ? `"${lang.font}", ` : "");
    applyFont(lang);
    return () => { live = false; };
  }, [lang]);

  // Spaces around a text (e.g. " · pay on" between values) are kept as written; the catalogue holds the trimmed text.
  const t = useCallback((text: string, vars?: Vars) => {
    const core = text.trim();
    if (core === text) return fill(catalog.messages[text] || text, vars);
    const lead = text.slice(0, text.indexOf(core)), trail = text.slice(text.indexOf(core) + core.length);
    return lead + fill(catalog.messages[core] || core, vars) + trail;
  }, [catalog]);
  const setUserLanguage = useCallback((c: string | null) => {
    const v = c && LANGUAGE_CODES.includes(c) ? c : null;
    try { if (v) localStorage.setItem(STORAGE_KEY, v); else localStorage.removeItem(STORAGE_KEY); } catch { /* storage blocked */ }
    setUserChoice(v);
  }, []);
  const setCompanyLanguage = useCallback((c: string | null) => setCompanyLang(c && LANGUAGE_CODES.includes(c) ? c : null), []);

  const value = useMemo(() => ({ lang, t, setUserLanguage, setCompanyLanguage, userChoice }), [lang, t, setUserLanguage, setCompanyLanguage, userChoice]);
  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>;
}

export const useI18n = () => useContext(I18nContext);
export const useT = () => useContext(I18nContext).t;

/** Language picker: the user's own choice on this device, or "company default". */
export function LanguageSelect({ className, includeDefault = true }: { className?: string; includeDefault?: boolean }) {
  const { lang, userChoice, setUserLanguage, t } = useI18n();
  return (
    <>
      <label className="sr-only" htmlFor="language-select">{t("Language")}</label>
      <select id="language-select" className={className} style={{ width: "auto" }} value={includeDefault ? userChoice ?? "" : lang.code}
        onChange={(e) => setUserLanguage(e.target.value || null)}>
        {includeDefault && <option value="">{t("Company default")}</option>}
        {LANGUAGES.map((l) => <option key={l.code} value={l.code} lang={l.code} title={l.english}>{l.native}</option>)}
      </select>
    </>
  );
}
