"use client";
import { useEffect, useRef, useState } from "react";

/** A box that opens under its button. It closes on Escape (the button gets the focus back), on a press elsewhere and when the focus moves on. */
export function usePopover() {
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const elsewhere = (e: Event) => { if (!box.current?.contains(e.target as Node)) setOpen(false); };
    const escape = (e: KeyboardEvent) => {
      if (e.key !== "Escape") return;
      if (box.current?.contains(document.activeElement)) box.current.querySelector("button")?.focus();
      setOpen(false);
    };
    document.addEventListener("pointerdown", elsewhere); document.addEventListener("focusin", elsewhere); document.addEventListener("keydown", escape);
    return () => { document.removeEventListener("pointerdown", elsewhere); document.removeEventListener("focusin", elsewhere); document.removeEventListener("keydown", escape); };
  }, [open]);

  return { open, setOpen, box };
}
