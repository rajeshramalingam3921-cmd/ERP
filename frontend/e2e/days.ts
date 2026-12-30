/** Today in the test companies: a new company keeps Indian time, whatever the clock of the machine that runs the tests says. */
export const today = () => new Date().toLocaleDateString("sv-SE", { timeZone: "Asia/Kolkata" });

export const addDays = (iso: string, days: number) => {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
};

/** The first and the last day of a month, `months` after the one of the date. */
export const monthAround = (iso: string, months = 0) => {
  const [y, m] = iso.split("-").map(Number);
  const day = (month: number, d: number) => new Date(Date.UTC(y, month, d)).toISOString().slice(0, 10);
  return { start: day(m - 1 + months, 1), end: day(m + months, 0) };
};
