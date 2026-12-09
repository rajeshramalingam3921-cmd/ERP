import { defineConfig, devices } from "@playwright/test";

// End-to-end tests run against an already-running stack (API + web). See README "End-to-end tests".
export default defineConfig({
  testDir: "./e2e",
  timeout: 60_000,
  fullyParallel: false,
  workers: 1, // specs share one database and company list
  retries: 0,
  reporter: [["list"]],
  // E2E_IGNORE_HTTPS_ERRORS=1 only for a test stack with a private certificate (deploy/env with RAJEX_TLS=internal).
  use: { baseURL: process.env.E2E_BASE_URL ?? "http://localhost:3000", ignoreHTTPSErrors: process.env.E2E_IGNORE_HTTPS_ERRORS === "1", trace: "off", screenshot: "only-on-failure" },
  projects: [
    { name: "desktop", use: { ...devices["Desktop Chrome"], viewport: { width: 1360, height: 900 } }, grepInvert: /@mobile/ },
    { name: "mobile", use: { ...devices["Pixel 7"] }, grep: /@mobile/, dependencies: ["desktop"] },
  ],
});
