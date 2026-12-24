// The reader's language for code outside React: the API client asks the server for it, and the formatters write dates in it.
// I18nProvider (i18n.tsx) keeps it in step with the screen.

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
const known = (code: string | null | undefined) => (code && LANGUAGES.some((l) => l.code === code) ? code : null);
export const languageOf = (code: string | null | undefined): Language => LANGUAGES.find((l) => l.code === code) ?? LANGUAGES[0];

const STORAGE_KEY = "vornlo-lang";
let own: string | null | undefined; // undefined until it is read
let company: string | null = null;

/** The user's own choice on this device; null when the company's default language applies. */
export function ownLanguage(): string | null {
  if (own === undefined) {
    try { own = known(localStorage.getItem(STORAGE_KEY)); } catch { own = null; /* storage blocked, or not in a browser */ }
  }
  return own;
}
export function setOwnLanguage(code: string | null): string | null {
  own = known(code);
  try { if (own) localStorage.setItem(STORAGE_KEY, own); else localStorage.removeItem(STORAGE_KEY); } catch { /* storage blocked */ }
  return own;
}
/** The default language of the open company (Administration → Localization). */
export const setCompanyDefault = (code: string | null): string | null => (company = known(code));

/** Accept-Language for the API: the language of the screen, or "*" as long as no company has said which: the server then takes the company's. */
export const requestLanguage = () => ownLanguage() ?? company ?? "*";

export type Messages = Record<string, string>;
export type Vars = Record<string, string | number | null | undefined>;
export const fill = (s: string, vars?: Vars) => (vars ? s.replace(/\{(\w+)\}/g, (m, k: string) => (k in vars ? String(vars[k] ?? "") : m)) : s);

let shown: { code: string; messages: Messages } = { code: "en", messages: {} };
/** The catalogue whose texts are on the screen now. */
export const setShown = (code: string, messages: Messages) => { shown = { code, messages }; };
export const shownLanguage = () => shown.code;
/** Translates English source text outside a component, where useT() cannot be called: the message of an error, for example. */
export const say = (text: string, vars?: Vars) => fill(shown.messages[text] || text, vars);
