import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.15: RFQ to several suppliers, technical scoring, award with a reason.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;

async function newCompany(page: Page, code: string, name: string) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`${name} ${code}`);
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByLabel("Require a second person").uncheck();
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
  return page.url().match(/\/c\/([0-9a-f-]{36})/)![1];
}

async function apiClient(request: APIRequestContext, companyId: string, who = email, pass = password) {
  const login = await request.post("/api/v1/auth/login", { data: { email: who, password: pass } });
  expect(login.ok(), await login.text()).toBeTruthy();
  const token = (await login.json()).accessToken as string;
  const base = `/api/v1/companies/${companyId}`;
  return async (method: "GET" | "POST" | "PUT", path: string, data?: unknown) => {
    const r = await request.fetch(`${base}${path}`, { method, data, headers: { authorization: `Bearer ${token}` } });
    expect(r.ok(), `${method} ${path}: ${r.status()} ${await r.text()}`).toBeTruthy();
    return r.json();
  };
}
test("request for quotation: issue, score, award", async ({ page }) => {
  const code = `RQ${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E RFQ");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requirePurchaseApproval: false });
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const sup = async (c: string) => (await call("POST", "/suppliers", { code: c, name: `Supplier ${c}`, stateCode: "33", paymentTermsDays: 30 })).id;
  const a = await sup("ALPHA");
  await sup("BETA");
  const pr = await call("POST", "/purchase-requisitions", { branchId, requisitionDate: "2026-12-01",
    lines: [{ description: "Bearings", quantity: 20, uom: "nos", estimatedRate: 50, accountId: acc("5200") }] });
  await call("POST", `/purchase-requisitions/${pr.id}/submit`);
  const prNow = await call("GET", `/purchase-requisitions/${pr.id}`);
  expect(prNow.status).toBe("Approved");

  await page.goto(`/c/${companyId}/rfqs`);
  await page.getByLabel("Requisition").selectOption({ index: 1 });
  await page.getByLabel("RFQ date").fill("2026-12-01");
  await page.getByLabel("Quotes due by").fill("2027-01-31");
  await page.getByTestId("rfq-suppliers").getByLabel("ALPHA · Supplier ALPHA").check();
  await page.getByTestId("rfq-suppliers").getByLabel("BETA · Supplier BETA").check();
  await page.getByRole("button", { name: "Create RFQ" }).click();
  await page.waitForURL(/\/rfqs\/[0-9a-f-]{36}/);
  await page.getByRole("button", { name: "Issue" }).click();
  await expect(page.getByText("RFQ issued.")).toBeVisible();
  // The number says "RFQ" already.
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(/^RFQ\/HO\/\S+$/);
  const rfqPath = new URL(page.url()).pathname;

  // Supplier answers are recorded as quotations: ALPHA 1,000 through the API, BETA 900 through the link on the page.
  const quote = (supplierId: string, rate: number) => call("POST", "/supplier-quotations", { requisitionId: pr.id, supplierId, quotationDate: "2026-12-05", validUntil: "2027-12-31",
    lines: [{ requisitionLineId: pr.lines[0].id, accountId: acc("5200"), quantity: 20, uom: "nos", rate, gstRate: 0, deliveryDays: 7 }] });
  await quote(a, 50);
  // The links and buttons of the row stand apart from each other.
  const place = async (name: string) => (await page.locator(".toolbar").getByRole("link", { name }).boundingBox())!;
  const list = await place("Supplier quotations"), record = await place("Record a supplier quotation →");
  expect(record.y >= list.y + list.height || record.x - (list.x + list.width) >= 6, JSON.stringify([list, record])).toBeTruthy();
  await page.getByRole("link", { name: "Record a supplier quotation →" }).click();
  await expect(page.getByRole("heading", { name: "Record supplier quotation" })).toBeVisible();
  await expect(page.locator(".page-header")).toContainText(pr.number ?? prNow.number);
  await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: "BETA · Supplier BETA (state 33)" });
  await page.getByLabel("Valid until").fill("2027-12-31");
  await page.getByLabel("Quoted rate line 1").fill("45");
  await page.getByLabel("GST rate line 1").fill("0");
  await page.getByRole("button", { name: "Save quotation" }).click();
  await expect(page.getByRole("heading", { name: `Quotation comparison · ${prNow.number}` })).toBeVisible();
  expect((await call("GET", `/supplier-quotations/comparison/${pr.id}`)).quotations.map((q: { supplierName: string }) => q.supplierName).sort()).toEqual(["Supplier ALPHA", "Supplier BETA"]);
  await page.goto(rfqPath);
  await page.locator(".toolbar").getByRole("link", { name: "Supplier quotations" }).click();
  await expect(page.getByRole("heading", { name: `Quotation comparison · ${prNow.number}` })).toBeVisible();
  await page.goto(rfqPath);
  await page.getByLabel("Supplier ALPHA technical score").fill("95");
  await page.getByLabel("Supplier BETA technical score").fill("50");
  await page.getByLabel("Supplier BETA notes").fill("Failed sample test");
  await page.getByRole("button", { name: "Save scores" }).click();
  await expect(page.getByText("Scores saved.")).toBeVisible();
  await expect(page.getByTestId("eval-Supplier BETA")).toContainText("Below technical minimum");
  await expect(page.getByTestId("eval-Supplier ALPHA")).toContainText("Ranked");
  if (shots) await page.screenshot({ path: `${shots}/rfq-evaluation.png`, fullPage: true });

  await page.getByTestId("eval-Supplier ALPHA").getByRole("button", { name: "Award…" }).click();
  await page.getByRole("button", { name: "Award and raise draft order" }).click();
  await expect(page.getByText("Awarded: a draft purchase order was raised.")).toBeVisible();
  await expect(page.getByRole("link", { name: "Record a supplier quotation →" })).toHaveCount(0);
  const rfqs = await call("GET", "/rfqs?status=Awarded");
  expect(rfqs).toHaveLength(1);
  const q = await call("GET", `/supplier-quotations/${rfqs[0].awardedQuotationId}`);
  expect(q.supplierId).toBe(a);
  expect(q.purchaseOrderId).toBeTruthy();
});
