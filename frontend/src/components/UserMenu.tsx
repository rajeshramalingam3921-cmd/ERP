"use client";
import Link from "@/components/Link";
import { useEffect, useState } from "react";
import { LanguageSelect, useI18n } from "@/lib/i18n";
import { usePopover } from "@/lib/usePopover";

const THEME_KEY = "rajex-theme";

/**
 * Language, theme, the user's account and sign out. A wide window shows them side by side in the top bar; a narrower one (tablet, phone,
 * zoomed page) has no room for that and shows the user's name instead, which opens them as a small menu. See .user-menu in globals.css.
 */
export function UserMenu({ name, onSignOut }: { name: string; onSignOut: () => void }) {
  const { t } = useI18n();
  const { open, setOpen, box } = usePopover();
  const [theme, setTheme] = useState("system");

  useEffect(() => { setTheme(localStorage.getItem(THEME_KEY) ?? "system"); }, []);
  const changeTheme = (value: string) => {
    setTheme(value);
    if (value === "system") { localStorage.removeItem(THEME_KEY); delete document.documentElement.dataset.theme; }
    else { localStorage.setItem(THEME_KEY, value); document.documentElement.dataset.theme = value; }
  };

  const label = `${name}: ${t("Language")}, ${t("Theme")}, ${t("Sign out")}`;
  return (
    <div className={`user-menu ${open ? "open" : ""}`} ref={box}>
      <button type="button" className="user-menu-btn" aria-expanded={open} aria-controls="user-menu-panel" aria-label={label} title={label} onClick={() => setOpen((o) => !o)}>
        <span className="user-initial" aria-hidden>{[...name.trim()][0]?.toUpperCase()}</span>
        <span className="user-menu-name" dir="auto">{name}</span><span className="user-menu-caret" aria-hidden>▾</span>
      </button>
      <div className="user-menu-panel" id="user-menu-panel">
        <LanguageSelect />
        <label className="sr-only" htmlFor="theme-select">{t("Theme")}</label>
        <select id="theme-select" style={{ width: "auto" }} value={theme} onChange={(e) => changeTheme(e.target.value)}>
          <option value="system">{t("System theme")}</option><option value="light">{t("Light")}</option><option value="dark">{t("Dark")}</option>
        </select>
        <Link className="topbar-user" href="/account" title={t("Account and signed-in devices")}>
          <span className="topbar-user-name" dir="auto">{name}</span><span className="topbar-user-page">{t("Account and signed-in devices")}</span>
        </Link>
        <button type="button" className="btn btn-ghost" onClick={onSignOut}>{t("Sign out")}</button>
      </div>
    </div>
  );
}
