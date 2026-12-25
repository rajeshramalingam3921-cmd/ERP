import { expect, test, type APIRequestContext, type Browser, type Page } from "@playwright/test";

// Approval chains: set up on the Approval workflows page and then followed by real documents. Each step is decided by another person, the document
// takes effect only with the last step, and a rejection starts the chain again. Names and amounts are test data.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const userPassword = "Chain-Pass-2026";

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });
const chainCard = (page: Page) => page.getByTestId("approval-chain");

async function signIn(page: Page, who = email, pass = password) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(who);
  await page.getByLabel("Password", { exact: true }).fill(pass);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
}

/** A company that asks for no approval by itself: whatever waits here waits because of a chain. */
async function newCompany(page: Page, code: string) {
  await signIn(page);
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`E2E Chains ${code}`);
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByLabel("Require a second person").uncheck();
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
  return page.url().match(/\/c\/([0-9a-f-]{36})/)![1];
}

async function apiClient(request: APIRequestContext, companyId: string) {
  const login = await request.post("/api/v1/auth/login", { data: { email, password } });
  expect(login.ok(), await login.text()).toBeTruthy();
  const token = (await login.json()).accessToken as string;
  return async (method: "GET" | "POST" | "PUT", path: string, data?: unknown) => {
    const r = await request.fetch(`/api/v1/companies/${companyId}${path}`, { method, data, headers: { authorization: `Bearer ${token}` } });
    expect(r.ok(), `${method} ${path}: ${r.status()} ${await r.text()}`).toBeTruthy();
    return r.json();
  };
}
type Call = Awaited<ReturnType<typeof apiClient>>;

/** Two people beside the administrator: the head of the department (first step) and the director (last step, may approve). */
async function people(call: Call, code: string) {
  const roles = await call("GET", "/roles") as { id: string; name: string }[];
  const role = (name: string) => roles.find((r) => r.name === name)!.id;
  const add = async (who: string, fullName: string, names: string[]) => {
    const address = `${who}-${code.toLowerCase()}@e2e.test`;
    await call("POST", "/users", { email: address, fullName, initialPassword: userPassword, roles: names.map((n) => ({ roleId: role(n) })) });
    return address;
  };
  return { role, head: await add("head", "Hema Head", ["Accountant", "Production", "Purchaser"]), director: await add("director", "Dev Director", ["Approver"]) };
}

async function as(browser: Browser, who: string) {
  const page = await (await browser.newContext({ viewport: { width: 1360, height: 900 } })).newPage();
  await signIn(page, who, userPassword);
  return page;
}

test("approval chain: set up on its page, then a journal passes it step by step", async ({ page, browser }) => {
  test.setTimeout(150_000);
  const code = `AC${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code);
  const call = await apiClient(page.request, companyId);
  const { head, director } = await people(call, code);

  // 1. The page explains the rules and refuses a chain nobody could finish.
  await nav(page, "Approval workflows").click();
  await expect(page.getByText("The document takes effect only with the last step")).toBeVisible();
  await page.getByRole("button", { name: "New workflow" }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Document type").selectOption("Journal");
  await dialog.getByRole("textbox", { name: "Name" }).fill("Large journals");
  await dialog.getByLabel("Min amount (₹)").fill("100000");
  await dialog.getByLabel("Step 1: label").fill("Department head");
  await dialog.getByLabel("Step 1: role").selectOption({ label: "Accountant" });
  await dialog.getByRole("button", { name: "+ Add level" }).click();
  await dialog.getByLabel("Step 2: label").fill("Managing director");
  await dialog.getByLabel("Step 2: role").selectOption({ label: "Viewer" });
  await dialog.getByRole("button", { name: "Save" }).click();
  await expect(dialog.getByText("The role 'Viewer' decides the last step: it needs the permission 'journal.approve'.")).toBeVisible();
  await dialog.getByLabel("Step 2: role").selectOption({ label: "Approver" });
  await dialog.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Workflow saved.")).toBeVisible();
  const row = page.getByRole("row", { name: /Large journals/ });
  await expect(row).toContainText("1. Department head — Accountant, active users: 1");
  await expect(row).toContainText("2. Managing director — Approver, active users: 1");
  if (shots) await page.screenshot({ path: `${shots}/approval-chain-setup.png`, fullPage: true });

  // 2. A small journal is outside the range and is posted as before; a large one has to be submitted.
  const accounts = await call("GET", "/accounts") as { id: string; code: string }[];
  const acc = (c: string) => accounts.find((a) => a.code === c)!.id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const draft = async (amount: number, narration: string) => (await call("POST", "/journals", {
    branchId, journalDate: "2026-05-10", narration, type: "Manual",
    lines: [{ accountId: acc("1121"), debit: amount, credit: 0 }, { accountId: acc("3100"), debit: 0, credit: amount }],
  })).id as string;
  const small = await draft(500, "Small entry");
  const large = await draft(250000, "New machine deposit");
  await page.goto(`/c/${companyId}/journals/${small}`);
  await expect(page.getByRole("button", { name: "Post", exact: true })).toBeVisible();
  await expect(chainCard(page)).toHaveCount(0);

  await page.goto(`/c/${companyId}/journals/${large}`);
  await expect(chainCard(page)).toContainText("Once submitted, the document needs these approvals, one after another.");
  await expect(page.getByRole("button", { name: "Post", exact: true })).toHaveCount(0);
  await page.getByRole("button", { name: "Submit for approval" }).click();
  await expect(page.getByText("Submitted for approval.")).toBeVisible();
  await expect(chainCard(page)).toContainText("Step 1 of 2");
  await expect(chainCard(page)).toContainText("Waiting for someone with the role Accountant.");
  await expect(page.getByRole("button", { name: /^Approve/ })).toHaveCount(0); // nobody decides on their own document

  // 3. First step, from the list of waiting documents. The director does not see it before.
  const dir = await as(browser, director);
  await dir.goto(`/c/${companyId}/approvals`);
  await expect(dir.getByText("Nothing is waiting for your approval.")).toBeVisible();
  const hd = await as(browser, head);
  await hd.goto(`/c/${companyId}/approvals`);
  const waiting = hd.getByRole("row", { name: /New machine deposit/ });
  await expect(waiting).toContainText("Step 1 of 2");
  await waiting.getByRole("button", { name: /^Review/ }).click();
  await expect(hd.getByRole("dialog")).toContainText("1 of 2: Department head (Accountant)");
  await hd.getByRole("dialog").getByLabel("Note (optional)").fill("Quotation checked");
  if (shots) await hd.screenshot({ path: `${shots}/approval-chain-review.png`, fullPage: true });
  await hd.getByRole("dialog").getByRole("button", { name: "Approve step 1 of 2" }).click();
  await expect(hd.getByText("Your approval is recorded. The document now waits for the next step.")).toBeVisible();
  await expect(hd.getByText("Nothing is waiting for your approval.")).toBeVisible();

  // 4. The last step returns it: the chain starts again after the next submission.
  await dir.goto(`/c/${companyId}/journals/${large}`);
  await expect(chainCard(dir)).toContainText("It is your turn to decide on this step.");
  await expect(chainCard(dir).getByRole("row", { name: /Department head/ })).toContainText("Quotation checked");
  await dir.getByRole("button", { name: "Reject" }).click();
  await dir.getByRole("dialog").getByRole("textbox").fill("Attach the invoice");
  await dir.getByRole("dialog").getByRole("button", { name: "Reject" }).click();
  await expect(chainCard(dir)).toContainText("Earlier decisions that no longer count (2)");
  await page.reload();
  await expect(page.getByText("Attach the invoice").first()).toBeVisible();
  await page.getByRole("button", { name: "Submit for approval" }).click();
  await expect(chainCard(page)).toContainText("Step 1 of 2");

  // 5. Both steps on the page of the journal; it is posted with the second one, not before.
  await hd.goto(`/c/${companyId}/journals/${large}`);
  await hd.getByRole("button", { name: "Approve step 1 of 2" }).click();
  await expect(hd.getByText("Your approval is recorded. The document now waits for the next step.")).toBeVisible();
  await expect(chainCard(hd)).toContainText("Waiting for someone with the role Approver.");
  await expect(hd.getByRole("button", { name: /^Approve/ })).toHaveCount(0);
  expect((await call("GET", `/journals/${large}`)).status).toBe("PendingApproval");
  await dir.reload();
  await dir.getByRole("button", { name: "Approve & post" }).click();
  await expect(dir.getByText("Approved and posted.")).toBeVisible();
  await expect(chainCard(dir).getByRole("row", { name: /Managing director/ })).toContainText("Dev Director");
  expect((await call("GET", `/journals/${large}`)).status).toBe("Posted");
  if (shots) await dir.screenshot({ path: `${shots}/approval-chain-journal.png`, fullPage: true });

  // 6. The same page in Tamil, with the explanation the server wrote about a role without people.
  await call("POST", "/workflows", { documentType: "SalesOrder", name: "Sales over limit", minAmount: 0, maxAmount: null, isActive: true,
    steps: [{ stepOrder: 1, roleId: (await call("GET", "/roles") as { id: string; name: string }[]).find((r) => r.name === "Sales")!.id, label: "Sales head" },
      { stepOrder: 2, roleId: (await call("GET", "/roles") as { id: string; name: string }[]).find((r) => r.name === "Approver")!.id, label: "Director" }] });
  await page.evaluate(() => localStorage.setItem("vornlo-lang", "ta"));
  await page.goto(`/c/${companyId}/workflows`);
  await expect(page.getByText("ஒப்புதல் சங்கிலிகள் எப்படிச் செயல்படுகின்றன")).toBeVisible();
  await expect(page.getByRole("row", { name: /Sales over limit/ })).toContainText("'Sales' பாத்திரம் 1 படி(களை) முடிவு செய்கிறது");
  if (shots) await page.screenshot({ path: `${shots}/approval-chain-tamil.png`, fullPage: true });
  await page.goto(`/c/${companyId}/journals/${large}`);
  await expect(chainCard(page)).toContainText("முடிவு செய்தவர்");
  await page.evaluate(() => localStorage.setItem("vornlo-lang", "en"));
});

test("approval chain: a production order is released and an order amendment applied only with the last step", async ({ page, browser }) => {
  test.setTimeout(150_000);
  const code = `AP${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code);
  const call = await apiClient(page.request, companyId);
  const { role, head, director } = await people(call, code);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requireStockAdjustmentApproval: false, requirePurchaseApproval: false });
  const chain = (documentType: string, name: string, minAmount: number, first: string) => call("POST", "/workflows", {
    documentType, name, minAmount, maxAmount: null, isActive: true,
    steps: [{ stepOrder: 1, roleId: role(first), label: "Department head" }, { stepOrder: 2, roleId: role("Approver"), label: "Managing director" }],
  });
  await chain("ProductionOrder", "Production release", 0, "Production");
  await chain("PurchaseOrder", "Large orders", 2000, "Purchaser");

  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const rm = await call("POST", "/items", { code: "RM", name: "Sheet", unitId: nos, type: "Stock", hsnCode: "7208", gstRate: 18 });
  const fg = await call("POST", "/items", { code: "FG", name: "Box", unitId: nos, type: "Stock", hsnCode: "8538", gstRate: 18 });
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: "2026-05-01", reason: "opening",
    lines: [{ itemId: rm.id, quantity: 100, unitCost: 10 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const bom = await call("POST", "/manufacturing/boms", { code: "BOM-FG", name: "Box BOM", finishedItemId: fg.id, outputQuantity: 1, isActive: true,
    lines: [{ componentItemId: rm.id, quantity: 2, scrapPercent: 0 }] });
  const mo = await call("POST", "/manufacturing/orders", { branchId, bomId: bom.id, sourceWarehouseId: wh, targetWarehouseId: wh, orderDate: "2026-05-10",
    plannedDate: "2026-05-15", plannedQuantity: 10 });

  await page.goto(`/c/${companyId}/production-orders/${mo.id}`);
  await expect(chainCard(page)).toContainText("Production release");
  await page.getByRole("button", { name: "Submit for approval" }).click();
  await expect(page.getByText("Submitted for approval.")).toBeVisible();
  await expect(page.getByText("200.00").first()).toBeVisible(); // 10 × 2 sheets at 10.00
  await expect(page.getByRole("button", { name: "Issue raw materials" })).toHaveCount(0);

  const hd = await as(browser, head);
  await hd.goto(`/c/${companyId}/production-orders/${mo.id}`);
  await hd.getByRole("button", { name: "Approve step 1 of 2" }).click();
  await expect(hd.getByText("Your approval is recorded. The document now waits for the next step.")).toBeVisible();
  const dir = await as(browser, director);
  await dir.goto(`/c/${companyId}/production-orders/${mo.id}`);
  await expect(chainCard(dir)).toContainText("It is your turn to decide on this step.");
  if (shots) await dir.screenshot({ path: `${shots}/approval-chain-production.png`, fullPage: true });
  await dir.getByRole("button", { name: "Approve & release order" }).click();
  await expect(dir.getByText("Production order approved and released.")).toBeVisible();
  await page.reload();
  await expect(page.getByRole("button", { name: "Issue raw materials" })).toBeVisible();

  // An order below the range is approved at once; its amendment to a value inside the range has to pass the chain.
  const expense = (await call("GET", "/accounts")).find((a: { code: string }) => a.code === "5200").id;
  const sup = await call("POST", "/suppliers", { code: "CHSUP", name: "Chain Supplier", stateCode: "33", paymentTermsDays: 30 });
  const po = await call("POST", "/purchase-orders", { branchId, supplierId: sup.id, orderDate: "2026-05-01",
    lines: [{ description: "Castings", accountId: expense, quantity: 10, uom: "nos", rate: 100, gstRate: 0 }] });
  expect((await call("POST", `/purchase-orders/${po.id}/submit`)).status).toBe("Approved");
  await page.goto(`/c/${companyId}/purchase-orders/${po.id}`);
  await page.getByRole("button", { name: "Amend order" }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Quantity line 1").fill("30");
  await dialog.getByLabel("Reason for amendment").fill("Bigger batch");
  await dialog.getByRole("button", { name: "Apply amendment" }).click();
  await expect(page.getByText("Submitted for approval.")).toBeVisible();
  await expect(chainCard(page)).toContainText("Large orders");
  expect((await call("GET", `/purchase-orders/${po.id}`)).totalAmount).toBe(1000);

  await hd.goto(`/c/${companyId}/approvals`);
  await hd.getByRole("row", { name: /Purchase order amendment/ }).getByRole("button", { name: /^Review/ }).click();
  await hd.getByRole("dialog").getByRole("button", { name: "Approve step 1 of 2" }).click();
  await expect(hd.getByText("Your approval is recorded. The document now waits for the next step.")).toBeVisible();
  expect((await call("GET", `/purchase-orders/${po.id}`)).totalAmount).toBe(1000);
  await dir.goto(`/c/${companyId}/approvals`);
  await dir.getByRole("row", { name: /Purchase order amendment/ }).getByRole("button", { name: /^Review/ }).click();
  await dir.getByRole("dialog").getByRole("button", { name: "Approve", exact: true }).click();
  await expect(dir.getByText("Nothing is waiting for your approval.")).toBeVisible();
  expect((await call("GET", `/purchase-orders/${po.id}`)).totalAmount).toBe(3000);
  await page.reload();
  await expect(page.getByTestId("po-amendments")).toContainText("Applied");
  if (shots) await page.screenshot({ path: `${shots}/approval-chain-amendment.png`, fullPage: true });
});
