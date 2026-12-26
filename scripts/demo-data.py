#!/usr/bin/env python3
"""Fills a NEW company with demo data for every department, through the public API only.

    python3 scripts/demo-data.py --api http://localhost:5080 --email <admin> --code DEMO
    (password: DEMO_ADMIN_PASSWORD, or asked for)

Every record goes through the same rules as a user's: one person prepares, another approves, stock and ledgers post
normally. It creates one company and its users, never changes another company, and refuses an existing company code.
It talks to localhost only unless --allow-remote is given: a posted demo company cannot be deleted again.
All names, tax numbers, rates and salaries are made up; tax and payroll rates are demo settings, not advice.
"""
import argparse, base64, contextlib, datetime as dt, getpass, json, os, random, sys, urllib.error, urllib.parse, urllib.request
from collections import OrderedDict

ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
ap.add_argument("--api", default="http://localhost:5080")
ap.add_argument("--email", required=True, help="a system administrator (may create companies)")
ap.add_argument("--code", default="DEMO", help="code of the new company")
ap.add_argument("--name", default="Kovai Pumps & Motors Pvt Ltd (Demo)")
ap.add_argument("--allow-remote", action="store_true")
ap.add_argument("--today", type=dt.date.fromisoformat, default=dt.date.today(), help="last day of the demo period (default: today)")
ap.add_argument("--verbose", action="store_true")
args = ap.parse_args()
if urllib.parse.urlparse(args.api).hostname not in ("localhost", "127.0.0.1", "::1") and not args.allow_remote:
    sys.exit("Refusing to write demo data to a server other than localhost (see --allow-remote).")
if args.allow_remote and "DEMO_USER_PASSWORD" not in os.environ:
    sys.exit("Set DEMO_USER_PASSWORD: the default password of the demo users is public and only for localhost.")

random.seed(7)
TODAY = args.today
MONTHS = 9  # the current month and the eight before it


def month(n):
    """First day of the month n months from now (0 = this month, -8 = the oldest demo month)."""
    y, m = divmod(TODAY.year * 12 + TODAY.month - 1 + n, 12)
    return dt.date(y, m + 1, 1)


def day(n, d):
    """Day d of month n, never later than today."""
    first = month(n)
    last = (month(n + 1) - dt.timedelta(days=1)).day
    return min(first.replace(day=min(d, last)), TODAY).isoformat()


def reached(n, d):
    """Whether day d of month n is not in the future."""
    return month(n).replace(day=d) <= TODAY


def ahead(days):
    return (TODAY + dt.timedelta(days=days)).isoformat()


START = month(1 - MONTHS)
FIRST_FY = dt.date(START.year if START.month >= 4 else START.year - 1, 4, 1)


# ---------------------------------------------------------------- API client and bookkeeping of what worked
class ApiError(Exception):
    pass


class Api:
    def __init__(self, email, password):
        self.email, self.token = email, None
        self.token = self("POST", "/auth/login", dict(email=email, password=password))["accessToken"]

    def __call__(self, method, path, body=None):
        req = urllib.request.Request(args.api.rstrip("/") + "/api/v1" + path, method=method,
                                     data=None if body is None else json.dumps(body).encode(), headers={"Content-Type": "application/json"})
        if self.token:
            req.add_header("Authorization", "Bearer " + self.token)
        try:
            with urllib.request.urlopen(req) as r:
                raw, kind = r.read(), r.headers.get("Content-Type", "")
        except urllib.error.HTTPError as e:
            raise ApiError(f"{method} {path.replace(COMPANY or '~~', '~')} as {self.email} -> {e.code} {e.read().decode(errors='replace')[:400]}") from None
        return json.loads(raw) if raw and "json" in kind else raw


COMPANY = ""
DEPT = "Setup"
RESULTS = OrderedDict()


@contextlib.contextmanager
def dept(name):
    global DEPT
    before, DEPT = DEPT, name
    RESULTS.setdefault(name, dict(ok=0, failed=[]))
    try:
        yield
    finally:
        DEPT = before


@contextlib.contextmanager
def step(label):
    """One business step: a failure is recorded and the run goes on with the next step."""
    res = RESULTS.setdefault(DEPT, dict(ok=0, failed=[]))
    try:
        yield
        res["ok"] += 1
        if args.verbose:
            print(f"  ok   [{DEPT}] {label}")
    except (ApiError, KeyError, IndexError, TypeError, StopIteration) as e:
        res["failed"].append((label, f"{type(e).__name__}: {e}"))
        print(f"  FAIL [{DEPT}] {label}\n       {type(e).__name__}: {e}")


def get(api, path):
    return api("GET", COMPANY + path)


def post(api, path, body=None):
    return api("POST", COMPANY + path, {} if body is None else body)


def put(api, path, body):
    return api("PUT", COMPANY + path, body)


def new(api, path, **body):
    return post(api, path, body)["id"]


def rows(x):
    return x if isinstance(x, list) else x.get("items", x.get("rows", []))


# ---------------------------------------------------------------- company, users, masters
admin = Api(args.email, os.environ.get("DEMO_ADMIN_PASSWORD") or getpass.getpass("Password: "))
if any(c["code"] == args.code.upper() for c in admin("GET", "/auth/me")["companies"]):
    sys.exit(f"Company {args.code} already exists. Choose another --code; demo data only goes into a new company.")
company = admin("POST", "/companies", dict(
    code=args.code.upper(), name=args.name, legalName="Kovai Pumps & Motors Private Limited", gstin="33AABCK1234F1Z5", pan="AABCK1234F", stateCode="33",
    address="14, SIDCO Industrial Estate, Coimbatore 641021", financialYearStartMonth=4, firstFinancialYearStart=FIRST_FY.isoformat(), requireJournalApproval=True))
COMPANY = "/companies/" + company["id"]
print(f"Company {company['code']} created; demo period {START} to {TODAY}.")

U, USERS = {}, []
USER_PASSWORD = os.environ.get("DEMO_USER_PASSWORD", "Demo-User-Pass-1")
DOMAIN = f"{args.code.lower()}.example.com"
with dept("Administration"):
    if TODAY >= FIRST_FY.replace(year=FIRST_FY.year + 1):
        with step("next financial year"):
            post(admin, "/financial-years", dict(startDate=FIRST_FY.replace(year=FIRST_FY.year + 1).isoformat(), endDate=FIRST_FY.replace(year=FIRST_FY.year + 2, month=3, day=31).isoformat()))
    roles = {r["name"]: r["id"] for r in get(admin, "/roles")}
    for key, name, rs in [
        ("md", "Meenakshi Raman (Managing Director)", ["Administrator"]),
        ("accounts", "Karthik Subramanian (Accounts)", ["Accountant"]),
        ("approver", "Lakshmi Narayanan (Finance Head)", ["Approver", "Asset approver", "Payroll approver"]),
        ("purchase", "Senthil Kumar (Purchase)", ["Purchaser"]),
        ("stores", "Murugan Velu (Stores)", ["Storekeeper"]),
        ("sales", "Divya Prakash (Sales)", ["Sales"]),
        ("dispatch", "Ravi Chandran (Dispatch)", ["Dispatcher"]),
        ("production", "Bala Ganesan (Production)", ["Production", "Storekeeper"]),
        ("quality", "Anitha Selvam (Quality)", ["Quality"]),
        ("maintenance", "Prabhu Raj (Maintenance)", ["Maintenance", "Storekeeper"]),
        ("hr", "Revathi Mohan (HR)", ["HR"]),
        ("payroll", "Suresh Babu (Payroll)", ["Payroll"]),
        ("ehs", "Vignesh Kannan (Safety)", ["EHS officer"]),
        ("ehshead", "Padma Srinivasan (EHS Head)", ["EHS manager"]),
        ("engineering", "Arun Prasad (Engineering)", ["Engineering"]),
        ("assets", "Geetha Rani (Assets)", ["Asset manager"]),
    ]:
        with step(f"user {key}"):
            email = f"{key}@{DOMAIN}"
            uid = new(admin, "/users", email=email, fullName=name, initialPassword=USER_PASSWORD, roles=[dict(roleId=roles[r]) for r in rs])
            U[key] = Api(email, USER_PASSWORD)
            U[key].uid = uid
            USERS.append((email, " + ".join(rs)))
md, acc, appr, buy, store, sell, ship, prod, qc, maint, hr, pay, ehs, ehshead, eng, asset = (
    U[k] for k in "md accounts approver purchase stores sales dispatch production quality maintenance hr payroll ehs ehshead engineering assets".split())

HO = get(admin, "/branches")[0]["id"]
A = {a["code"]: a["id"] for a in get(admin, "/accounts")}
UNIT = {u["code"]: u["id"] for u in get(admin, "/units")}
WH = {w["code"]: w["id"] for w in get(admin, "/warehouses")}

with dept("Administration"):
    with step("head office GSTIN and second branch"):
        put(admin, f"/branches/{HO}", dict(code="HO", name="Coimbatore Plant", gstin="33AABCK1234F1Z5", stateCode="33", address="14, SIDCO Industrial Estate, Coimbatore 641021", isActive=True))
        BLR = new(admin, "/branches", code="BLR", name="Bengaluru Depot", gstin="29AABCK1234F1Z3", stateCode="29", address="7, Peenya 2nd Stage, Bengaluru 560058", isActive=True)
    with step("department and designation masters"):
        DEP = {c: new(admin, "/departments", code=c, name=n, isActive=True) for c, n in [
            ("FIN", "Finance"), ("PUR", "Purchase"), ("STR", "Stores"), ("SAL", "Sales & Service"), ("PRD", "Production"), ("QUA", "Quality"),
            ("MNT", "Maintenance"), ("HRD", "Human Resources"), ("ENG", "Engineering"), ("EHS", "Safety"), ("LOG", "Logistics")]}
        DES = {c: new(admin, "/designations", code=c, name=n, isActive=True) for c, n in [
            ("MGR", "Manager"), ("ENGR", "Engineer"), ("EXEC", "Executive"), ("SUP", "Supervisor"), ("TECH", "Technician"), ("OPR", "Machine Operator")]}
    with step("extra ledgers"):
        for code, name, typ, sub, parent in [
            ("1122", "Kovai Co-op Bank - Current A/c", "Asset", "Bank", "1120"), ("2145", "Provision for Gratuity", "Liability", "None", "2100"),
            ("2146", "Provision for Leave Encashment", "Liability", "None", "2100"), ("2155", "PF, ESI and Professional Tax Payable", "Liability", "None", "2100"),
            ("1155", "Inter-branch Clearing", "Asset", "None", "1100"), ("5120", "Production Overhead Absorbed", "Expense", "None", "5000"), ("5130", "Job Work Charges", "Expense", "None", "5000"),
            ("5310", "Employer PF and ESI", "Expense", "None", "5000"), ("5320", "Gratuity and Leave Encashment", "Expense", "None", "5000"),
            ("5650", "Repairs and Maintenance", "Expense", "None", "5000"), ("5750", "Freight Outward", "Expense", "None", "5000"),
            ("5760", "Marketing and Exhibitions", "Expense", "None", "5000")]:
            A[code] = new(admin, "/accounts", code=code, name=name, type=typ, subtype=sub, parentId=A[parent], isGroup=False, isActive=True)
    with step("profit centres and cost centres"):
        PC = {c: new(admin, "/profit-centres", code=c, name=n, responsiblePerson=p, isActive=True) for c, n, p in [
            ("PC-PUMP", "Pumps Division", "Bala Ganesan"), ("PC-MOTOR", "Motors Division", "Arun Prasad"), ("PC-SVC", "Service Division", "Divya Prakash")]}
        CC = {c: new(admin, "/cost-centres", code=c, name=n, isProfitCentre=False, isActive=True, profitCentreId=PC[p]) for c, n, p in [
            ("CC-ASSY", "Assembly Shop", "PC-PUMP"), ("CC-WIND", "Winding Shop", "PC-MOTOR"), ("CC-ADMIN", "Administration", "PC-PUMP"), ("CC-SERV", "Field Service", "PC-SVC")]}
    with step("warehouses"):
        WH["FG"] = new(admin, "/warehouses", branchId=HO, code="FG", name="Finished goods store", isActive=True)
        WH["BLR"] = new(admin, "/warehouses", branchId=BLR, code="BLR", name="Bengaluru depot store", isActive=True)
        WH["JOB"] = new(admin, "/warehouses", branchId=HO, code="JOB", name="Job work return bay", isActive=True)
    with step("approval workflow"):
        post(admin, "/workflows", dict(documentType="PurchaseOrder", name="High value purchase", minAmount=5000000, maxAmount=None, isActive=True,
                                       steps=[dict(stepOrder=1, roleId=roles["Approver"], label="Finance Head"), dict(stepOrder=2, roleId=roles["Administrator"], label="Managing Director")]))
    with step("localization and notification template"):
        put(admin, "/admin/localization", dict(timeZone="Asia/Kolkata", dateFormat="DayMonthNameYear", numberGrouping="Indian", language="en"))
        put(admin, "/admin/notification-templates/ApprovalRequest", dict(titleTemplate="{document} {headline}", bodyTemplate="Rs {amount} - {detail}", isActive=True))
    with step("API key for the integration page"):
        post(admin, "/admin/api-keys", dict(name="Warehouse app (demo)", scopes=["items.read", "stock.read"], expiresOn=ahead(30)))

with dept("Tax"):
    with step("GST rates and settings"):
        for rate in (0, 5, 18, 40):
            post(admin, "/gst-rates", dict(rate=rate, description=f"GST {rate}%", effectiveFrom=FIRST_FY.isoformat()))
        put(admin, "/tax-settings", dict(enforceGstRates=True, minHsnDigits=4, b2clThreshold=100000, tdsRoundToRupee=True))
    TDS = {}
    with step("TDS sections"):
        for code, name, ind, oth, single, agg in [("194C", "Contractors", 1, 2, 30000, 100000), ("194J", "Professional fees", 10, 10, 50000, 50000)]:
            TDS[code] = new(admin, "/tds-sections", code=code, name=name + " (demo rates)", thresholdMode="FullAmountOnceExceeded", payableAccountId=A["2130"], isActive=True,
                            rates=[dict(effectiveFrom=FIRST_FY.isoformat(), rateIndividual=ind, rateOther=oth, rateNoPan=20, singleThreshold=single, aggregateThreshold=agg)])

ITEM, PRICE, SUPP, CUST, SP = {}, {}, {}, {}, {}
with dept("Procurement"):
    with step("suppliers"):
        for code, name, state, pan, tds in [
            ("SUP-COPPER", "Sakthi Copper Wires", "33", "AAACS1111C", None), ("SUP-CAST", "Kongu Castings", "33", "AAACK2222D", None),
            ("SUP-BEAR", "Deccan Bearings", "29", "AAACD3333E", None), ("SUP-PACK", "Nila Packaging", "33", "AAACN4444F", None),
            ("SUP-MACH", "Vetri Machining Works", "33", "AAACV5555G", "194C"), ("SUP-AUDIT", "Iyer & Associates", "33", "AAAFI6666H", "194J")]:
            SUPP[code] = new(buy, "/suppliers", code=code, name=name, legalName=name, gstin=f"{state}{pan}1Z{len(SUPP)}", pan=pan, stateCode=state, address="Industrial Area",
                             email=f"sales@{code.lower()}.example.com", phone=f"98430{len(SUPP):05d}", paymentTermsDays=30, isActive=True, gstTreatment="Registered", deducteeType="Other",
                             tdsSectionId=TDS.get(tds))
with dept("Sales"):
    with step("salespersons and customers"):
        for code, name in [("SP1", "Divya Prakash"), ("SP2", "Naveen Raj")]:
            SP[code] = new(sell, "/salespersons", code=code, name=name, email=f"{code.lower()}@{DOMAIN}", phone="9843100001", isActive=True)
        for code, name, state, pan, limit in [
            ("CUS-ANNAI", "Annai Agro Traders", "33", "AABCA1111J", 2500000), ("CUS-GREEN", "Green Field Irrigation", "33", "AABCG2222K", 3000000),
            ("CUS-SRV", "SRV Builders", "33", "AABCS3333L", 2000000), ("CUS-MYS", "Mysuru Water Systems", "29", "AABCM4444M", 3000000),
            ("CUS-KER", "Periyar Pump House", "32", "AABCP5555N", 2000000), ("CUS-SMALL", "Sangeetha Hardwares", "33", "AABCS6666P", 100000)]:
            CUST[code] = new(sell, "/customers", code=code, name=name, legalName=name, gstin=f"{state}{pan}1Z{len(CUST)}", pan=pan, stateCode=state,
                             billingAddress="Main Road", shippingAddress="Main Road", email=f"accounts@{code.lower()}.example.com", phone=f"98940{len(CUST):05d}",
                             paymentTermsDays=30, creditLimit=limit, salespersonId=SP["SP1" if len(CUST) % 2 else "SP2"], isActive=True, gstTreatment="Registered")
with dept("Inventory"):
    with step("item categories and items"):
        CAT = {c: new(store, "/item-categories", code=c, name=n, isActive=True) for c, n in [("RM", "Raw material"), ("FG", "Finished goods"), ("SP", "Spares and consumables"), ("SVC", "Services")]}
        for code, name, cat, unit, hsn, sale, cost, extra in [
            ("RM-COPPER", "Copper winding wire 22 SWG", "RM", "KG", "7408", 0, 820, dict(reorderLevel=150, reorderQuantity=500)),
            ("RM-CASTING", "Pump casting CI", "RM", "NOS", "7325", 0, 450, dict(reorderLevel=80, reorderQuantity=200)),
            ("RM-SHAFT", "Rotor shaft SS410", "RM", "NOS", "8483", 0, 220, dict(reorderLevel=80, reorderQuantity=200)),
            ("RM-ROD", "Steel rod SS410 25 mm", "RM", "KG", "7222", 0, 130, dict(reorderLevel=20, reorderQuantity=100)),
            ("RM-LAM", "Stator lamination", "RM", "KG", "7226", 0, 95, dict(reorderLevel=500, reorderQuantity=1500)),
            ("RM-BEARING", "Ball bearing 6205", "RM", "NOS", "8482", 0, 85, dict(reorderLevel=150, reorderQuantity=500, inspectionRequired=True)),
            ("RM-SEAL", "Mechanical seal 20 mm", "RM", "NOS", "8484", 0, 120, dict(reorderLevel=600, reorderQuantity=400)),
            ("RM-PAINT", "Epoxy paint blue", "RM", "LTR", "3208", 0, 280, dict(trackBatch=True, trackExpiry=True)),
            ("RM-CARTON", "Corrugated carton", "RM", "NOS", "4819", 0, 45, dict(alternate="BOX")),
            ("FG-PUMP1", "Submersible pump 1 HP", "FG", "NOS", "8413", 4200, 2500, dict(trackSerial=True)),
            ("FG-PUMP2", "Submersible pump 2 HP", "FG", "NOS", "8413", 6800, 3400, dict()),
            ("FG-MOTOR3", "Induction motor 3 HP", "FG", "NOS", "8501", 9200, 3600, dict()),
            ("TR-PANEL", "Pump control panel", "FG", "NOS", "8537", 2400, 1600, dict(barcode="8901234500017")),
            ("SP-BELT", "V-belt B52", "SP", "NOS", "4010", 0, 180, dict()), ("SP-OIL", "Hydraulic oil 68", "SP", "LTR", "2710", 0, 160, dict()),
            ("SVC-INSTALL", "Pump installation service", "SVC", "NOS", "9987", 1500, 0, dict(type="Service")),
        ]:
            alt = extra.pop("alternate", None)
            body = dict(code=code, name=name, categoryId=CAT[cat], unitId=UNIT[unit], type="Stock", hsnCode=hsn, gstRate=18, salesRate=sale or None, purchaseRate=cost or None,
                        reorderLevel=0, reorderQuantity=0, isActive=True, alternateUnits=[dict(unitId=UNIT[alt], factor=50)] if alt else [])
            body["incomeAccountId"] = A["4200" if extra.get("type") == "Service" else "4100"]
            body.update(extra)
            ITEM[code] = new(store, "/items", **body)
            PRICE[code] = (sale, cost)
    with step("warehouse bins"):
        for i, code in enumerate(["FG-PUMP1", "FG-PUMP2", "FG-MOTOR3", "TR-PANEL"], 1):
            b = new(store, "/warehouse-bins", warehouseId=WH["FG"], code=f"A-{i:02d}", zone="A", aisle="1", rack=str(i), bin="1", maxCapacity=500, isActive=True)
            post(store, f"/warehouse-bins/assign-item/{ITEM[code]}", dict(binId=b))

L = lambda account, debit=0, credit=0, **kw: dict(accountId=A[account], debit=debit, credit=credit, **kw)


def journal(date, narration, *lines, approve=True, **kw):
    j = post(acc, "/journals", dict(branchId=HO, journalDate=date, narration=narration, type="Manual", lines=list(lines), **kw))
    post(acc, f"/journals/{j['id']}/submit")
    return post(appr, f"/journals/{j['id']}/approve") if approve else j


with dept("Finance"):
    with step("company posting rules"):
        put(admin, "", dict(name=args.name, legalName="Kovai Pumps & Motors Private Limited", gstin="33AABCK1234F1Z5", pan="AABCK1234F", stateCode="33",
                            address="14, SIDCO Industrial Estate, Coimbatore 641021", requireJournalApproval=True, requirePurchaseApproval=True, requirePaymentApproval=True,
                            purchasePriceTolerancePercent=2, requireSalesOrderApproval=True, inventoryValuationMethod="WeightedAverage", requireStockAdjustmentApproval=True, hardStockReservations=False))
    with step("opening capital, loan and cash"):
        journal(START.isoformat(), "Capital introduced and term loan received", L("1121", 6500000), L("1122", 1000000), L("1110", 100000), L("3100", 0, 5600000), L("2210", 0, 2000000))


# ---------------------------------------------------------------- reusable document flows
def adjust(kind, wh, date, lines, reason, approve=True, api=None, **kw):
    s = post(api or store, "/stock-adjustments", dict(warehouseId=WH[wh], kind=kind, adjustmentDate=date, reason=reason, lines=lines, **kw))
    post(api or store, f"/stock-adjustments/{s['id']}/submit")
    return post(appr, f"/stock-adjustments/{s['id']}/approve") if approve else s


def order(supplier, date, lines, approve=True, **kw):
    """lines: (item code, quantity, rate) or a ready line."""
    p = post(buy, "/purchase-orders", dict(branchId=kw.pop("branch", HO), supplierId=SUPP[supplier], orderDate=date, expectedDate=kw.pop("expected", date), lines=[
        x if isinstance(x, dict) else dict(itemId=ITEM[x[0]], accountId=A["1140"], description=x[0], quantity=x[1], uom="", rate=x[2], gstRate=18) for x in lines], **kw))
    post(buy, f"/purchase-orders/{p['id']}/submit")
    return post(appr, f"/purchase-orders/{p['id']}/approve") if approve else get(buy, f"/purchase-orders/{p['id']}")


def receive(po, date, wh="MAIN", share=1.0, **extra):
    g = post(store, "/goods-receipts", dict(purchaseOrderId=po["id"], receiptDate=date, warehouseId=WH[wh], supplierDeliveryNote=f"DC-{po['number'][-4:]}", lines=[
        dict(purchaseOrderLineId=l["id"], quantity=int(l["quantity"] * share), **extra) for l in po["lines"]]))
    return post(store, f"/goods-receipts/{g['id']}/post")


def bill(grn, supplier, date, rate_change=0, **kw):
    v = post(acc, "/supplier-invoices", dict(branchId=HO, supplierId=SUPP[supplier], supplierInvoiceNumber=f"INV-{random.randint(10000, 99999)}", invoiceDate=date, postingDate=date, lines=[
        dict(goodsReceiptLineId=l["id"], description=l.get("description"), quantity=l["quantity"], rate=l["rate"] + rate_change, gstRate=18) for l in grn["lines"]], **kw))
    return post(acc, f"/supplier-invoices/{v['id']}/post")


def expense_bill(supplier, date, account, amount, what, **kw):
    v = post(acc, "/supplier-invoices", dict(branchId=HO, supplierId=SUPP[supplier], supplierInvoiceNumber=f"INV-{random.randint(10000, 99999)}", invoiceDate=date, postingDate=date,
                                             lines=[dict(accountId=A[account], description=what, quantity=1, rate=amount, gstRate=18)], **kw))
    return post(acc, f"/supplier-invoices/{v['id']}/post")


def owed(doc):
    return doc.get("outstanding", doc.get("balanceDue", doc.get("openAmount", doc.get("total"))))


def pay_bill(v, supplier, date, amount=None, advance=0, approve=True, mode="BankTransfer"):
    amount = amount or owed(v)
    p = post(acc, "/supplier-payments", dict(branchId=HO, supplierId=SUPP[supplier], paymentDate=date, paidFromAccountId=A["1121"], amount=amount + advance, mode=mode,
                                             reference=f"NEFT{random.randint(100000, 999999)}", allocations=[dict(supplierInvoiceId=v["id"], amount=amount)] if v else []))
    post(acc, f"/supplier-payments/{p['id']}/submit")
    return post(appr, f"/supplier-payments/{p['id']}/approve") if approve else p


SERIALS = []  # pump serial numbers in the finished goods store


def sale_line(code, qty, discount=0):
    svc = code == "SVC-INSTALL"
    return dict(itemId=ITEM[code], description=code, quantity=qty, uom="", rate=PRICE[code][0], discountPercent=discount, gstRate=18, priceIncludesTax=False, **(dict(accountId=A["4200"]) if svc else {}))


def sales_order(customer, date, lines, approve=True, **kw):
    s = post(sell, "/sales-orders", dict(branchId=HO, customerId=CUST[customer], orderDate=date, expectedDeliveryDate=date, customerPoNumber=f"PO/{random.randint(100, 999)}", lines=lines, **kw))
    s = post(sell, f"/sales-orders/{s['id']}/submit")
    return post(appr, f"/sales-orders/{s['id']}/approve") if approve and s["status"] != "Approved" else get(sell, f"/sales-orders/{s['id']}")


def deliver(so, date, share=1.0, dispatch=True, wh="FG", confirm=True, pack=False):
    lines = []
    for l in so["lines"]:
        if l.get("itemId") == ITEM["SVC-INSTALL"]:
            continue
        q = max(1, int(l["quantity"] * share))
        lines.append(dict(salesOrderLineId=l["id"], quantity=q, serialNos=[SERIALS.pop(0) for _ in range(q)] if l.get("itemId") == ITEM["FG-PUMP1"] else []))
    d = post(ship, "/deliveries", dict(salesOrderId=so["id"], deliveryDate=date, warehouseId=WH[wh], transporter="KRS Roadlines", vehicleNumber="TN38AB1234", lines=lines))
    if pack:
        post(ship, f"/deliveries/{d['id']}/packages", dict(packageType="Carton", grossWeightKg=42, netWeightKg=38, dimensions="60x40x40 cm", marks="KEEP DRY", lines=[dict(deliveryLineId=l["id"], quantity=l["quantity"]) for l in d["lines"]]))
    if dispatch:
        d = post(ship, f"/deliveries/{d['id']}/dispatch")
        if confirm:
            post(ship, f"/deliveries/{d['id']}/confirm", dict(deliveredOn=date, receivedBy="Store keeper"))
    return d


def invoice(customer, date, delivery=None, lines=None, **kw):
    if delivery:
        lines = [dict(deliveryLineId=l["id"], quantity=l["quantity"], rate=l["rate"], discountPercent=l.get("discountPercent", 0), gstRate=18, description=l.get("description"), priceIncludesTax=False)
                 for l in delivery["lines"]]
    v = post(acc, "/sales-invoices", dict(branchId=HO, customerId=CUST[customer], invoiceDate=date, lines=lines, tcsRate=0, exchangeRate=1, **kw))
    return post(acc, f"/sales-invoices/{v['id']}/post")


def collect(v, customer, date, share=1.0, **kw):
    amount = round(owed(v) * share, 2)
    r = post(acc, "/customer-receipts", dict(branchId=HO, customerId=CUST[customer], receiptDate=date, depositAccountId=A["1121"], amount=amount - kw.get("tdsAmount", 0), mode="BankTransfer",
                                             reference=f"UTR{random.randint(100000, 999999)}", allocations=[dict(salesInvoiceId=v["id"], amount=amount)], **{"tdsAmount": 0, **kw}))
    return post(acc, f"/customer-receipts/{r['id']}/post")


# ---------------------------------------------------------------- people, needed by several departments
EMP = {}
with dept("HR"):
    with step("employees"):
        for i, (code, name, dep, des, joined, gender) in enumerate([
            ("E001", "Bala Ganesan", "PRD", "MGR", "2016-06-01", "Male"), ("E002", "Divya Prakash", "SAL", "MGR", "2018-07-16", "Female"),
            ("E003", "Anitha Selvam", "QUA", "ENGR", "2019-01-10", "Female"), ("E004", "Prabhu Raj", "MNT", "SUP", "2019-08-05", "Male"),
            ("E005", "Karthik Subramanian", "FIN", "EXEC", "2020-02-03", "Male"), ("E006", "Kumaran Das", "PRD", "OPR", "2021-04-12", "Male"),
            ("E007", "Selvi Arumugam", "PRD", "OPR", "2021-09-01", "Female"), ("E008", "Ibrahim Khan", "PRD", "TECH", "2022-03-21", "Male"),
            ("E009", "Joseph Xavier", "STR", "EXEC", "2022-11-14", "Male"), ("E010", "Naveen Raj", "SAL", "EXEC", "2023-05-08", "Male"),
            ("E011", "Kavitha Ramesh", "HRD", "EXEC", "2023-08-01", "Female"), ("E012", "Manoj Pillai", "PRD", "OPR", day(-6, 1), "Male")]):
            EMP[code] = new(hr, "/employees", branchId=BLR if code == "E010" else HO, code=code, name=name, departmentId=DEP[dep], designationId=DES[des], managerId=EMP.get("E001") if dep == "PRD" else None,
                            employmentType="Permanent", dateOfJoining=joined, workEmail=f"{name.split()[0].lower()}.{code.lower()}@{DOMAIN}", workPhone=f"98650{i:05d}",
                            personal=dict(dateOfBirth=f"{1980 + i}-0{i % 9 + 1}-15", gender=gender, address="Coimbatore", pan=f"ABCPE{1000 + i}K", uan=f"1000000000{i:02d}", esiNumber=f"56000000{i:02d}",
                                          bankName="Kovai Co-op Bank", bankAccountNumber=f"60010020{i:04d}", bankIfsc="KCBL0001234"))

BATCH = {}
with dept("Inventory"):
    with step("opening stock"):
        q = lambda code, qty, **kw: dict(itemId=ITEM[code], quantity=qty, unitCost=PRICE[code][1], serialNos=[], fromBlocked=False, **kw)
        BATCH[1] = "PNT-A1"
        adjust("Opening", "MAIN", START.isoformat(), [q("RM-COPPER", 220), q("RM-CASTING", 120), q("RM-SHAFT", 120), q("RM-LAM", 700), q("RM-BEARING", 260), q("RM-SEAL", 130), q("RM-CARTON", 300), q("RM-ROD", 90),
                                                      q("RM-PAINT", 260, batchNo=BATCH[1], expiryDate=ahead(20)), q("SP-BELT", 20), q("SP-OIL", 40)], "Opening stock")
        SERIALS += [f"KP1-OP{n:03d}" for n in range(1, 31)]
        adjust("Opening", "FG", START.isoformat(), [dict(q("FG-PUMP1", 30), serialNos=list(SERIALS)), q("FG-PUMP2", 25), q("FG-MOTOR3", 20), q("TR-PANEL", 60)], "Opening stock")

# ---------------------------------------------------------------- production masters
BOM, WC = {}, {}
with dept("Production"):
    with step("work centres"):
        for code, name, rate, cap in [("WC-WIND", "Winding section", 180, 16), ("WC-ASSY", "Assembly line", 150, 16), ("WC-TEST", "Testing bench", 220, 8)]:
            WC[code] = new(md, "/manufacturing/work-centres", code=code, name=name, branchId=HO, costRatePerHour=rate, capacityHoursPerDay=cap, isActive=True)
    for code, scale in [("FG-PUMP1", 1.0), ("FG-PUMP2", 1.6), ("FG-MOTOR3", 2.1)]:
        with step(f"BOM and routing {code}"):
            comp = [("RM-SHAFT", 1), ("RM-COPPER", round(1.2 * scale, 2)), ("RM-LAM", round(3.5 * scale, 2)), ("RM-BEARING", 2), ("RM-PAINT", 0.15), ("RM-CARTON", 1)]
            if "PUMP" in code:
                comp += [("RM-CASTING", 1), ("RM-SEAL", 1)]
            BOM[code] = new(md, "/manufacturing/boms", code="BOM-" + code[3:], name=f"{code} standard BOM", finishedItemId=ITEM[code], outputQuantity=1, standardOverhead=100, isActive=True,
                            lines=[dict(componentItemId=ITEM[c], quantity=n, scrapPercent=1 if c == "RM-COPPER" else 0) for c, n in comp])
            put(md, f"/manufacturing/boms/{BOM[code]}/routing", dict(operations=[
                dict(sequence=10, workCentreId=WC["WC-WIND"], description="Stator winding", setupMinutes=30, runMinutesPerUnit=18),
                dict(sequence=20, workCentreId=WC["WC-ASSY"], description="Assembly", setupMinutes=20, runMinutesPerUnit=15),
                dict(sequence=30, workCentreId=WC["WC-TEST"], description="Performance test", setupMinutes=10, runMinutesPerUnit=6)]))

SERIAL_NO = iter(range(1, 10000))


def make(code, n, d, qty, scrap=0, finish=True, batch=1):
    """Production order: release, issue materials, confirm operations, receive finished goods."""
    o = post(prod, "/manufacturing/orders", dict(branchId=HO, bomId=BOM[code], sourceWarehouseId=WH["MAIN"], targetWarehouseId=WH["FG"], orderDate=day(n, d), plannedDate=day(n, d + 5) if finish else ahead(4),
                                                 plannedQuantity=qty, overheadCost=0))
    oid = o["id"]
    post(prod, f"/manufacturing/orders/{oid}/release")
    o = get(prod, f"/manufacturing/orders/{oid}")
    paint = next(c for c in o["components"] if c["componentCode"] == "RM-PAINT")
    post(prod, f"/manufacturing/orders/{oid}/issue", dict(issueDate=day(n, d + 1), overrides=[dict(componentId=paint["id"], batchNo=BATCH[batch], serialNos=[])]))
    if not finish:
        return o
    for op in get(prod, f"/manufacturing/boms/{BOM[code]}/routing")["operations"]:
        post(prod, f"/manufacturing/orders/{oid}/confirmations", dict(
            routingOperationId=op["id"], confirmationDate=day(n, d + 4), shift="A", operator=random.choice(["Kumaran Das", "Selvi Arumugam", "Ibrahim Khan"]),
            goodQuantity=qty - scrap, scrapQuantity=scrap if op["sequence"] == 30 else 0, reworkQuantity=1 if op["sequence"] == 20 and n % 3 == 0 else 0, setupMinutes=op["setupMinutes"],
            runMinutes=round(op["runMinutesPerUnit"] * qty * random.uniform(0.9, 1.2)), downtimeMinutes=random.choice([0, 0, 25, 40]) if op["sequence"] == 10 else 0, downtimeReason="Changeover"))
    serials = [f"KP1-{next(SERIAL_NO):04d}" for _ in range(qty - scrap)] if code == "FG-PUMP1" else []
    done = post(prod, f"/manufacturing/orders/{oid}/complete", dict(completionDate=day(n, d + 5), completedQuantity=qty - scrap, scrapQuantity=scrap, overheadCost=100 * qty, overheadAccountId=A["5120"], finishedSerialNos=serials, backflush=False))
    SERIALS.extend(serials)
    return done


def inspect_receipt(grn, date, reject=0):
    """Incoming inspection of the bearings: they stay in quality stock until the usage decision."""
    for l in grn["lines"]:
        if l["itemId"] != ITEM["RM-BEARING"]:
            continue
        lots = [x for x in rows(get(qc, "/quality/lots?pageSize=100")) if x.get("goodsReceiptId") == grn["id"]]
        lot = lots[0] if lots else post(qc, "/quality/lots", dict(origin="Incoming", itemId=l["itemId"], branchId=HO, goodsReceiptId=grn["id"], quantity=l["quantity"], sampleSize=5, inspectionDate=date))
        lot = get(qc, f"/quality/lots/{lot['id']}")
        put(qc, f"/quality/lots/{lot['id']}/results", dict(results=[
            dict(characteristicId=c["id"], measuredValue=25.01 if c["kind"] == "Measured" else None, passed=None if c["kind"] == "Measured" else True) for c in lot["characteristics"]]))
        return post(qc, f"/quality/lots/{lot['id']}/decision", dict(acceptedQuantity=l["quantity"] - reject, rejectedQuantity=reject, note="Checked against drawing"))


with dept("Quality"):
    with step("inspection plans and gauges"):
        put(qc, f"/quality/plans/{ITEM['RM-BEARING']}", dict(characteristics=[dict(name="Bore diameter", kind="Measured", lowerLimit=24.99, upperLimit=25.02, unit="mm"), dict(name="Free rotation", kind="PassFail")]))
        put(qc, f"/quality/plans/{ITEM['FG-PUMP1']}", dict(characteristics=[dict(name="Discharge head", kind="Measured", lowerLimit=28, upperLimit=36, unit="m"), dict(name="Leak test", kind="PassFail")]))
        for i, (code, name) in enumerate([("GA-001", "Vernier caliper 150 mm"), ("GA-002", "Micrometer 0-25 mm"), ("GA-003", "Pressure gauge 10 bar")]):
            gid = new(qc, "/quality/gauges", code=code, name=name, location="QC lab", intervalDays=[180, 365, 90][i], retired=False)
            post(qc, f"/quality/gauges/{gid}/calibrations", dict(calibrationDate=day(-5, 10), passed=True, certificateNo=f"CAL-{100 + i}", performedBy="Kovai Calibration Lab"))

# ---------------------------------------------------------------- nine months of trading, in date order
GRNS, BILLS, INVOICES, DELIVERIES, ORDERS, DONE_ORDERS = [], [], [], [], [], []
CUSTOMERS = ["CUS-ANNAI", "CUS-GREEN", "CUS-SRV", "CUS-MYS", "CUS-KER"]
for k, n in enumerate(range(1 - MONTHS, 1)):
    vol = lambda base: round(base * 7 * (1 + 0.05 * k))  # monthly quantities, growing 5 % of the first month each month
    due = n + 1  # paid or collected in the next month
    label = month(n).strftime("%b %Y")
    with dept("Procurement"):
        for sup, lines in [("SUP-COPPER", [("RM-COPPER", vol(66), 820 + 5 * k), ("RM-LAM", vol(188), 95)]), ("SUP-CAST", [("RM-CASTING", vol(29), 450), ("RM-SHAFT", vol(37), 220)]),
                           ("SUP-BEAR", [("RM-BEARING", vol(75), 85), ("RM-SEAL", vol(29), 120)]), ("SUP-PACK", [("RM-CARTON", vol(38), 45)])]:
            with step(f"buy from {sup} {label}"):
                po = order(sup, day(n, 2), lines, expected=day(n, 5))
                grn = receive(po, day(n, 5 if sup != "SUP-CAST" or k % 3 else 9))
                GRNS.append((grn, sup, n))
                if sup == "SUP-BEAR":
                    with dept("Quality"), step(f"incoming inspection {label}"):
                        inspect_receipt(grn, day(n, 6), reject=12 if k in (2, 5) else 0)
                v = bill(grn, sup, day(n, 8 if sup != "SUP-CAST" or k % 3 else 10))
                BILLS.append((v, sup, n))
        if k == 4:
            with step("paint, batch 2"):
                BATCH[2] = "PNT-B2"
                g = receive(order("SUP-PACK", day(n, 2), [("RM-PAINT", 260, 285)]), day(n, 3), batchNo=BATCH[2], expiryDate=ahead(240))
                BILLS.append((bill(g, "SUP-PACK", day(n, 8)), "SUP-PACK", n))
        if k in (1, 5):
            with step(f"control panels {label}"):
                g = receive(order("SUP-BEAR", day(n, 3), [("TR-PANEL", 110, 1600)]), day(n, 6), wh="FG")
                BILLS.append((bill(g, "SUP-BEAR", day(n, 8)), "SUP-BEAR", n))
    with dept("Production"):
        for code, qty, d in [("FG-PUMP1", vol(16), 10), ("FG-PUMP2", vol(12), 12), ("FG-MOTOR3", vol(8), 14)]:
            if not reached(n, d + 5):
                continue
            with step(f"make {code} {label}"):
                DONE_ORDERS.append(make(code, n, d, qty, scrap=3 if (k + d) % 4 == 0 else 0, batch=2 if k >= 5 else 1))
    with dept("Sales"):
        for i, c in enumerate(CUSTOMERS):
            d = 18 + i
            if not reached(n, d):
                continue
            with step(f"order to invoice {c} {label}"):
                mix = [[sale_line("FG-PUMP1", vol(6)), sale_line("TR-PANEL", 6)], [sale_line("FG-PUMP2", vol(7), 5)], [sale_line("FG-MOTOR3", vol(4)), sale_line("TR-PANEL", 5)],
                       [sale_line("FG-PUMP1", vol(6)), sale_line("FG-PUMP2", vol(4), 3)], [sale_line("FG-MOTOR3", vol(3), 4), sale_line("FG-PUMP1", vol(3))]][i]
                so = sales_order(c, day(n, d - 3), mix, salespersonId=SP["SP1" if i % 2 else "SP2"])
                ORDERS.append((so, c, n))
                dl = deliver(so, day(n, d), confirm=not (n >= -3 and c in ("CUS-MYS", "CUS-KER")))  # these go by carrier, see Logistics
                DELIVERIES.append((dl, c, n))
                INVOICES.append((invoice(c, day(n, d), delivery=dl, salespersonId=SP["SP1" if i % 2 else "SP2"]), c, n))
    with dept("Finance"):
        with step(f"rent, power and bank charges {label}"):
            journal(day(n, 3), f"Factory rent {label}", L("5400", 45000, costCentreId=CC["CC-ADMIN"]), L("1121", 0, 45000))
            journal(day(n, 7), f"Electricity {label}", L("5500", 28000 + 900 * k, costCentreId=CC["CC-WIND"]), L("1121", 0, 28000 + 900 * k))
            journal(day(n, 24), f"Bank charges {label}", L("5700", 1180), L("1121", 0, 1180))
        with step(f"contra: cash from bank {label}"):
            cv = post(acc, "/contra-vouchers", dict(branchId=HO, voucherDate=day(n, 4), fromAccountId=A["1121"], toAccountId=A["1110"], amount=15000, reference="Cash withdrawal"))
            post(acc, f"/contra-vouchers/{cv['id']}/submit")
            post(appr, f"/contra-vouchers/{cv['id']}/approve")
            journal(day(n, 21), f"Tea, travel and stationery {label}", L("5800", 11500, costCentreId=CC["CC-ADMIN"]), L("1110", 0, 11500))
    # Last month's bills and invoices are settled this month; the newest ones and one customer stay open.
    with dept("Finance"):
        for v, sup, m in [b for b in BILLS if b[2] == n - 1]:
            with step(f"pay {sup} {label}"):
                pay_bill(v, sup, day(n, 6))
        for v, c, m in [x for x in INVOICES if x[2] == n - 1 and reached(n, 17)]:
            if c == "CUS-KER" and k in (6, 7, 8) or c == "CUS-SRV" and k == 8:
                continue  # overdue, for ageing and dunning
            with step(f"collect from {c} {label}"):
                collect(v, c, day(n, 17), share=0.6 if c == "CUS-GREEN" and k >= 7 else 1.0)

# ---------------------------------------------------------------- procurement: the documents beyond the plain cycle
with dept("Procurement"):
    with step("requisition, RFQ, two quotations and award"):
        r = post(buy, "/purchase-requisitions", dict(branchId=HO, requisitionDate=day(-1, 3), requiredBy=ahead(15), notes="Copper for the January plan", lines=[
            dict(description="Copper winding wire 22 SWG", quantity=150, uom="KG", estimatedRate=850)]))
        post(buy, f"/purchase-requisitions/{r['id']}/submit")
        r = post(appr, f"/purchase-requisitions/{r['id']}/approve")
        rfq = new(buy, "/rfqs", requisitionId=r["id"], rfqDate=day(-1, 5), responseDueDate=ahead(5), technicalWeight=30, minimumTechnicalScore=50, terms="Delivered at Coimbatore", supplierIds=[SUPP["SUP-COPPER"], SUPP["SUP-MACH"], SUPP["SUP-PACK"]])
        post(buy, f"/rfqs/{rfq}/issue")
        for sup, rate, days in [("SUP-COPPER", 842, 7), ("SUP-MACH", 858, 5)]:
            new(buy, "/supplier-quotations", requisitionId=r["id"], supplierId=SUPP[sup], quotationDate=day(-1, 8), validUntil=ahead(30), supplierReference=f"Q-{rate}", lines=[
                dict(requisitionLineId=r["lines"][0]["id"], itemId=ITEM["RM-COPPER"], accountId=A["1140"], description="Copper winding wire 22 SWG", quantity=150, uom="KG", rate=rate, gstRate=18, deliveryDays=days)])
        put(buy, f"/rfqs/{rfq}/evaluation", dict(scores=[dict(supplierId=SUPP["SUP-COPPER"], technicalScore=88, notes="Regular source", declined=False),
                                                         dict(supplierId=SUPP["SUP-MACH"], technicalScore=70, notes="Trader", declined=False), dict(supplierId=SUPP["SUP-PACK"], declined=True)]))
        post(buy, f"/rfqs/{rfq}/award", dict(supplierId=SUPP["SUP-COPPER"], orderDate=day(-1, 10), reason="Lowest price and best score"))
    with step("open requisition waiting for approval"):
        r = post(buy, "/purchase-requisitions", dict(branchId=HO, requisitionDate=day(0, 20), requiredBy=ahead(20), lines=[dict(description="Safety shoes", quantity=20, uom="NOS", estimatedRate=950, accountId=A["5800"])]))
        post(buy, f"/purchase-requisitions/{r['id']}/submit")
    with step("purchase contract"):
        c = post(buy, "/purchase-contracts", dict(branchId=HO, supplierId=SUPP["SUP-CAST"], contractDate=day(-2, 1), validFrom=day(-2, 1), validTo=ahead(180), supplierReference="RC-2026", terms="Rate firm for the period", lines=[
            dict(description="Pump casting CI", itemId=ITEM["RM-CASTING"], accountId=A["1140"], uom="NOS", quantity=500, rate=445, gstRate=18)]))
        post(buy, f"/purchase-contracts/{c['id']}/submit")
        c = post(appr, f"/purchase-contracts/{c['id']}/approve")
        order("SUP-CAST", day(0, 21), [dict(contractLineId=c["lines"][0]["id"], itemId=ITEM["RM-CASTING"], accountId=A["1140"], description="Pump casting CI", quantity=40, uom="NOS", rate=445, gstRate=18)], expected=ahead(10))
    with step("purchase order with an amendment"):
        po = order("SUP-BEAR", day(0, 15), [("RM-SEAL", 60, 120)], expected=ahead(7))
        am = post(buy, f"/purchase-orders/{po['id']}/amendments", dict(reason="Higher plan for January", expectedDate=ahead(9), lines=[dict(lineId=po["lines"][0]["id"], quantity=100, rate=118)], newLines=[]))
        aid = am.get("id") or am["amendments"][-1]["id"]
        post(appr, f"/purchase-orders/{po['id']}/amendments/{aid}/approve")
    with step("purchase order waiting for approval"):
        order("SUP-PACK", day(0, 22), [("RM-CARTON", 400, 44)], approve=False, expected=ahead(6))
    with step("part receipt, billed with a price difference (match exception)"):
        po = order("SUP-MACH", day(0, 10), [("RM-SHAFT", 40, 225)], expected=day(0, 14))
        bill(receive(po, day(0, 15), share=0.5), "SUP-MACH", day(0, 18), rate_change=15)
    with step("landed cost on a receipt"):
        g, sup, _ = next(x for x in reversed(GRNS) if x[1] == "SUP-CAST")
        lc = new(store, "/landed-costs", branchId=HO, voucherDate=day(0, 11), basis="Value", charges=[dict(kind="Freight", description="Lorry freight", amount=2600), dict(kind="Insurance", description="Transit insurance", amount=400)], goodsReceiptIds=[g["id"]])
        post(appr, f"/landed-costs/{lc}/post")
        expense_bill("SUP-PACK", day(0, 12), "1146", 3000, "Freight and insurance on castings", deductTds=False, tdsWaiverReason="Not applicable")
    with step("service order and service entry sheet"):
        po = order("SUP-MACH", day(0, 5), [dict(accountId=A["5650"], description="Machine shop AMC visits", quantity=4, uom="NOS", rate=12000, gstRate=18)], expected=ahead(20))
        s = post(store, "/service-entry-sheets", dict(purchaseOrderId=po["id"], entryDate=day(0, 20), periodFrom=day(0, 5), periodTo=day(0, 20), workDone="Two preventive visits", supplierReference="JOB-88", lines=[dict(purchaseOrderLineId=po["lines"][0]["id"], quantity=2)]))
        post(store, f"/service-entry-sheets/{s['id']}/submit")
        post(appr, f"/service-entry-sheets/{s['id']}/approve")
    with step("purchase return with debit note"):
        v, sup, _ = next(b for b in reversed(BILLS) if b[1] == "SUP-CAST")
        n = post(acc, "/supplier-debit-notes", dict(supplierInvoiceId=v["id"], noteDate=day(0, 14), reason="PurchaseReturn", reasonText="Blow holes in casting", warehouseId=WH["MAIN"], lines=[dict(supplierInvoiceLineId=v["lines"][0]["id"], quantity=2, rate=v["lines"][0]["rate"], serialNos=[])]))
        post(acc, f"/supplier-debit-notes/{n['id']}/submit")
        post(appr, f"/supplier-debit-notes/{n['id']}/approve")
    with step("supplier bank account"):
        b = post(acc, f"/suppliers/{SUPP['SUP-COPPER']}/bank-accounts", dict(accountName="Sakthi Copper Wires", accountNumber="50200011112222", ifsc="KCBL0004321", bankName="Kovai Co-op Bank", branchName="Peelamedu"))
        post(md, f"/suppliers/{SUPP['SUP-COPPER']}/bank-accounts/{b['id']}/approve")

# ---------------------------------------------------------------- finance: contractors, TDS, advances, returns, controlling
with dept("Tax"):
    for n in (-3, -2, -1):
        with step(f"contractor bill with TDS and challan {month(n):%b %Y}"):
            v = expense_bill("SUP-MACH", day(n, 12), "5130", 48000, "Shaft grinding job work", tdsSectionId=TDS["194C"], deductTds=True)
            w = expense_bill("SUP-AUDIT", day(n, 13), "5800", 60000, "Internal audit fee", tdsSectionId=TDS["194J"], deductTds=True)
            pay_bill(v, "SUP-MACH", day(n, 25))
            pend = get(acc, f"/tds-challans/pending/{month(n)}")
            lines = [dict(tdsSectionId=x.get("tdsSectionId") or x.get("sectionId"), amount=x.get("pending") or x.get("pendingAmount") or x.get("amount")) for x in (pend if isinstance(pend, list) else pend.get("sections") or pend.get("lines"))]
            if n < -1:
                c = post(acc, "/tds-challans", dict(branchId=HO, challanDate=day(n + 1, 6), paidFromAccountId=A["1121"], periodMonth=month(n).isoformat(), bsrCode="0510308", challanSerial=f"{10010 + n}", lines=lines))
                post(acc, f"/tds-challans/{c['id']}/submit")
                post(appr, f"/tds-challans/{c['id']}/approve")
    with step("GSTR-2B reconciliation"):
        inward = get(acc, f"/reports/tax/gst-inward?from={month(-1)}&to={day(-1, 31)}")
        entries = [dict(supplierGstin=r["gstin"], invoiceNumber=r["supplierInvoiceNumber"], invoiceDate=r["invoiceDate"], taxableValue=r["taxableAmount"], cgst=r["cgst"], sgst=r["sgst"], igst=r["igst"]) for r in rows(inward)[:4]]
        post(acc, "/reports/tax/gstr2b-reconcile", dict(**{"from": month(-1).isoformat(), "to": day(-1, 31)}, entries=entries, tolerance=1))

with dept("Finance"):
    with step("supplier advance adjusted against a later bill"):
        v = expense_bill("SUP-PACK", day(-1, 12), "5800", 5000, "Printed labels", deductTds=False, tdsWaiverReason="Goods")
        p = post(acc, "/supplier-payments", dict(branchId=HO, supplierId=SUPP["SUP-PACK"], paymentDate=day(-1, 9), paidFromAccountId=A["1122"], amount=10000, mode="Cheque", reference="000121", allocations=[]))
        post(acc, f"/supplier-payments/{p['id']}/submit")
        post(appr, f"/supplier-payments/{p['id']}/approve")
        post(acc, f"/supplier-payments/{p['id']}/adjustments", dict(supplierInvoiceId=v["id"], amount=5900, adjustmentDate=day(-1, 14)))
    with step("payment proposal"):
        due = rows(get(acc, f"/payment-proposals/due-bills?dueOnOrBefore={ahead(20)}&branchId={HO}"))[:3]
        pp = post(acc, "/payment-proposals", dict(branchId=HO, proposalDate=day(0, 20), paymentDate=TODAY.isoformat(), dueOnOrBefore=ahead(20), paidFromAccountId=A["1121"], mode="BankTransfer", lines=[
            dict(supplierInvoiceId=b.get("supplierInvoiceId") or b.get("invoiceId") or b["id"], amount=b["outstanding"]) for b in due]))
        post(acc, f"/payment-proposals/{pp['id']}/submit")
    with step("supplier payment waiting for approval"):
        v, sup, _ = BILLS[-1]
        pay_bill(v, sup, day(0, 23), approve=False)
    with step("vendor statement reconciliation"):
        v, sup, _ = next(b for b in BILLS if b[1] == "SUP-COPPER" and b[2] == 0)
        new(acc, "/vendor-reconciliations", supplierId=SUPP[sup], fromDate=month(0).isoformat(), toDate=TODAY.isoformat(), statementBalance=v["totalAmount"] + 2500, lines=[
            dict(date=v["invoiceDate"], reference=v["supplierInvoiceNumber"], description="Invoice", debit=0, credit=v["totalAmount"]), dict(date=day(0, 20), reference="DN-77", description="Transport charged", debit=0, credit=2500)])
    with step("accrual with automatic reversal"):
        journal(day(-1, 30), "Accrued audit fee", L("5800", 20000), L("2150", 0, 20000), autoReverseOn=month(0).isoformat())
        post(appr, "/journals/auto-reversals/run", dict(asOf=TODAY.isoformat()))
    with step("journal waiting for approval"):
        journal(day(0, 24), "Year-end stationery provision", L("5800", 7500, costCentreId=CC["CC-ADMIN"]), L("2150", 0, 7500), approve=False)
    with step("internal order with cost"):
        io = new(acc, "/internal-orders", code="IO-AGRI26", name="Agri Intex exhibition", orderType="Event", costCentreId=CC["CC-ADMIN"], budget=150000, startDate=month(-3).isoformat(), endDate=ahead(30))
        post(acc, f"/internal-orders/{io}/release")
        journal(day(-3, 18), "Exhibition stall rent", L("5760", 65000, internalOrderId=io, costCentreId=CC["CC-ADMIN"]), L("1121", 0, 65000))
    with step("budget"):
        fy = next(f for f in get(acc, "/financial-years") if f["startDate"] <= TODAY.isoformat() <= f["endDate"])
        fy0 = dt.date.fromisoformat(fy["startDate"])
        months = [dt.date(fy0.year + (fy0.month - 1 + i) // 12, (fy0.month - 1 + i) % 12 + 1, 1).isoformat() for i in range(12)]
        post(acc, "/budgets", dict(financialYearId=fy["id"], name="Operating budget", lines=[dict(accountId=A[c], month=m, amount=a) for c, a in [("4100", 1700000), ("5100", 850000), ("5300", 400000), ("5400", 45000), ("5500", 32000), ("5800", 30000)] for m in months]))
        b = get(acc, "/budgets")[0]
        post(acc, f"/budgets/{b['id']}/submit")
        post(appr, f"/budgets/{b['id']}/approve")
    with step("foreign currency and exchange gain"):
        post(admin, "/currencies", dict(code="USD", name="US Dollar", symbol="$", decimalPlaces=2, isActive=True))
        for n, r in [(-2, 83.9), (-1, 84.4), (0, 84.9)]:
            post(admin, "/currencies/rates", dict(currencyCode="USD", effectiveDate=month(n).isoformat(), rateToBase=r))
        post(acc, "/currencies/forex-gain-loss", dict(branchId=HO, entryDate=day(0, 10), currencyCode="USD", foreignAmount=2000, originalRate=83.9, settlementRate=84.9, counterAccountId=A["1121"], reference="Export advance"))
    with step("account clearing suggestions"):
        sug = get(acc, f"/gl-clearings/suggestions?accountId={A['2150']}&asOf={TODAY}")
        g = rows(sug) if not isinstance(sug, dict) or "groups" not in sug else sug["groups"]
        if g:
            post(acc, "/gl-clearings", dict(accountId=A["2150"], clearingDate=TODAY.isoformat(), journalLineIds=g[0].get("journalLineIds") or [x.get("journalLineId") or x["id"] for x in g[0]["lines"]]))

# ---------------------------------------------------------------- sales: the documents beyond the plain cycle
with dept("Sales"):
    line = lambda c, q, **k: sale_line(c, q, **k)
    with step("price list"):
        pl = new(sell, "/price-lists", code="DEALER", name="Dealer price list", kind="Sales", validFrom=START.isoformat(), isDefault=False, isActive=True, items=[
            dict(itemId=ITEM["FG-PUMP1"], minQuantity=1, rate=4200, discountPercent=0), dict(itemId=ITEM["FG-PUMP1"], minQuantity=10, rate=4050, discountPercent=0), dict(itemId=ITEM["FG-PUMP2"], minQuantity=1, rate=6700, discountPercent=0)])
        post(sell, f"/price-lists/assign-customer/{CUST['CUS-ANNAI']}", dict(priceListId=pl))
    with step("enquiry to quotation"):
        e = new(sell, "/sales-enquiries", branchId=HO, enquiryDate=day(0, 8), customerId=CUST["CUS-GREEN"], source="Phone", subject="Pumps for drip project", requiredBy=ahead(25), lines=[dict(itemId=ITEM["FG-PUMP2"], description="2 HP pump", quantity=12, uom="NOS", targetRate=6500)])
        q = post(sell, f"/sales-enquiries/{e}/quotation", dict(branchId=HO, customerId=CUST["CUS-GREEN"], quoteDate=day(0, 9), validUntil=ahead(20), lines=[line("FG-PUMP2", 12, discount=3)]))
        new(sell, "/sales-enquiries", branchId=HO, enquiryDate=day(0, 21), prospectName="Thanjavur Farmers Co-op", contactName="Mani", contactPhone="9843000000", source="Website", subject="Control panels", lines=[dict(itemId=ITEM["TR-PANEL"], description="Panel", quantity=15, uom="NOS")])
    with step("quotations: sent, lost, converted"):
        mk = lambda c, d, ls: new(sell, "/quotations", branchId=HO, customerId=CUST[c], quoteDate=d, validUntil=ahead(15), terms="30 days", lines=ls)
        post(sell, f"/quotations/{mk('CUS-MYS', day(0, 12), [line('FG-MOTOR3', 6)])}/send")
        lost = mk("CUS-SRV", day(-1, 12), [line("FG-MOTOR3", 10)])
        post(sell, f"/quotations/{lost}/send")
        post(sell, f"/quotations/{lost}/lost", dict(reason="Price"))
        won = mk("CUS-ANNAI", day(0, 14), [line("FG-PUMP2", 4)])
        post(sell, f"/quotations/{won}/send")
        qd = get(sell, f"/quotations/{won}")
        sales_order("CUS-ANNAI", day(0, 16), [dict(line("FG-PUMP2", 4), sourceLineId=qd["lines"][0]["id"])], quotationId=won)
    with step("sales contract with an order"):
        c = post(sell, "/sales-contracts", dict(branchId=HO, customerId=CUST["CUS-GREEN"], contractDate=day(-1, 1), validFrom=day(-1, 1), validTo=ahead(150), customerReference="ARC-9", lines=[line("FG-PUMP2", 60, discount=6)]))
        post(sell, f"/sales-contracts/{c['id']}/submit")
        c = post(appr, f"/sales-contracts/{c['id']}/approve")
        sales_order("CUS-GREEN", day(0, 18), [dict(line("FG-PUMP2", 5, discount=6), contractLineId=c["lines"][0]["line"]["id"])])
    with step("order over the credit limit, waiting for approval"):
        sales_order("CUS-SMALL", day(0, 20), [line("FG-MOTOR3", 14)], approve=False)
    with step("order delivered in part"):
        so = sales_order("CUS-MYS", day(0, 19), [line("TR-PANEL", 10)])
        with dept("Logistics"):
            DELIVERIES.append((deliver(so, day(0, 21), share=0.5, confirm=False, pack=True), "CUS-MYS", 0))
    with step("service invoice"):
        INVOICES.append((invoice("CUS-SRV", day(0, 16), lines=[dict(itemId=ITEM["SVC-INSTALL"], accountId=A["4200"], description="Installation of 6 pumps", hsnCode="9987", quantity=6, uom="NOS", rate=1500, discountPercent=0, gstRate=18, priceIncludesTax=False)]), "CUS-SRV", 0))
    with step("sales return with credit note"):
        v, c, _ = next(x for x in reversed(INVOICES) if x[1] == "CUS-GREEN")
        n = post(acc, "/customer-notes", dict(kind="CreditNote", salesInvoiceId=v["id"], noteDate=day(0, 23), reason="SalesReturn", reasonText="Noise in motor", warehouseId=WH["FG"], lines=[
            dict(salesInvoiceLineId=v["lines"][0]["id"], quantity=1, rate=v["lines"][0]["rate"], serialNos=[])]))
        post(acc, f"/customer-notes/{n['id']}/submit")
        post(appr, f"/customer-notes/{n['id']}/approve")
    with step("customer advance refunded"):
        r = post(acc, "/customer-receipts", dict(branchId=HO, customerId=CUST["CUS-SMALL"], receiptDate=day(0, 5), depositAccountId=A["1121"], amount=20000, mode="Upi", reference="UPI-5521", allocations=[], tdsAmount=0))
        post(acc, f"/customer-receipts/{r['id']}/post")
        f = post(acc, "/customer-refunds", dict(branchId=HO, customerId=CUST["CUS-SMALL"], refundDate=day(0, 12), source="Receipt", customerReceiptId=r["id"], paidFromAccountId=A["1121"], amount=8000, mode="BankTransfer", reference="RF-1"))
        post(acc, f"/customer-refunds/{f['id']}/submit")
        post(appr, f"/customer-refunds/{f['id']}/approve")
    with step("retail POS bills"):
        for d, items, mode in [(15, [("TR-PANEL", 1)], "Cash"), (19, [("FG-PUMP2", 1)], "Upi"), (23, [("TR-PANEL", 2)], "Cash")]:
            post(md, "/pos/checkout", dict(branchId=HO, warehouseId=WH["FG"], saleDate=day(0, d), depositAccountId=A["1110" if mode == "Cash" else "1121"], paymentMode=mode, amountTendered=20000 if mode == "Cash" else None, lines=[
                dict(itemId=ITEM[c], quantity=q, rate=PRICE[c][0], discountPercent=0, priceIncludesTax=False, serialNos=[]) for c, q in items]))
with dept("Finance"):
    with step("dunning run and follow-up"):
        post(sell, "/dunning/runs", dict(branchId=HO, noticeDate=TODAY.isoformat(), customerIds=[CUST["CUS-KER"]], minDaysOverdue=1, intervalDays=7))
        post(sell, f"/dunning/customers/{CUST['CUS-KER']}/notes", dict(noteDate=day(0, 22), kind="Promise", note="Will pay after harvest", promiseDate=ahead(12), promiseAmount=50000))

# ---------------------------------------------------------------- inventory
with dept("Inventory"):
    with step("two-step transfer to Bengaluru, part received"):
        t = post(store, "/stock-transfers", dict(fromWarehouseId=WH["FG"], toWarehouseId=WH["BLR"], transferDate=day(0, 17), mode="TwoStep", lines=[dict(itemId=ITEM["TR-PANEL"], quantity=10, serialNos=[])]))
        t = post(store, f"/stock-transfers/{t['id']}/post")
        post(store, f"/stock-transfers/{t['id']}/receive", dict(receiptDate=day(0, 20), lines=[dict(transferLineId=t["lines"][0]["id"], quantity=6, serialNos=[])]))
    with step("one-step transfer"):
        t = post(store, "/stock-transfers", dict(fromWarehouseId=WH["MAIN"], toWarehouseId=WH["FG"], transferDate=day(0, 18), mode="OneStep", lines=[dict(itemId=ITEM["RM-CARTON"], quantity=20, serialNos=[])]))
        post(store, f"/stock-transfers/{t['id']}/post")
    with step("stock issue and an adjustment waiting for approval"):
        adjust("Issue", "MAIN", day(0, 13), [dict(itemId=ITEM["RM-CARTON"], quantity=3, serialNos=[], fromBlocked=False)], "Water damage")
        adjust("Issue", "MAIN", day(0, 22), [dict(itemId=ITEM["SP-OIL"], quantity=5, serialNos=[], fromBlocked=False)], "Machine top-up", approve=False)
    with step("cycle count"):
        put(store, f"/cycle-counts/plans/{WH['MAIN']}", dict(daysA=30, daysB=60, daysC=90, isActive=True))
        cc = post(store, "/cycle-counts", dict(warehouseId=WH["MAIN"], countDate=TODAY.isoformat(), itemIds=[ITEM["RM-CASTING"], ITEM["RM-SHAFT"], ITEM["RM-CARTON"]], blind=False))
        put(store, f"/cycle-counts/{cc['id']}/counts", dict(lines=[dict(lineId=l["id"], countedQuantity=(l.get("systemQuantity") or l.get("bookQuantity") or 0) - (1 if i == 0 else 0), note="Counted twice" if i == 0 else None) for i, l in enumerate(cc["lines"])]))
        post(store, f"/cycle-counts/{cc['id']}/submit")
    with step("planning parameters"):
        for c in ("RM-COPPER", "RM-CASTING", "RM-BEARING"):
            put(store, f"/supply-chain/items/{ITEM[c]}/planning", dict(leadTimeDays=7, safetyMethod="DaysOfDemand", safetyQuantity=0, safetyDays=10))

# ---------------------------------------------------------------- production
with dept("Production"):
    with step("orders in progress, on hold and waiting to start"):
        wip = make("FG-PUMP2", 0, 22, 6, finish=False, batch=2)
        post(prod, f"/manufacturing/orders/{wip['id']}/confirmations", dict(workCentreId=WC["WC-WIND"], confirmationDate=TODAY.isoformat(), shift="A", operator="Selvi Arumugam", goodQuantity=6, scrapQuantity=0, reworkQuantity=0, setupMinutes=30, runMinutes=110, downtimeMinutes=20, downtimeReason="MaterialShortage"))
        o = post(prod, "/manufacturing/orders", dict(branchId=HO, bomId=BOM["FG-PUMP1"], sourceWarehouseId=WH["MAIN"], targetWarehouseId=WH["FG"], orderDate=day(0, 23), plannedDate=ahead(6), plannedQuantity=8, overheadCost=0))
        post(prod, f"/manufacturing/orders/{o['id']}/release")
        post(prod, f"/manufacturing/orders/{o['id']}/hold", dict(reason="Waiting for bearings inspection"))
        o = post(prod, "/manufacturing/orders", dict(branchId=HO, bomId=BOM["FG-MOTOR3"], sourceWarehouseId=WH["MAIN"], targetWarehouseId=WH["FG"], orderDate=day(0, 24), plannedDate=ahead(12), plannedQuantity=30, overheadCost=0))
        post(prod, f"/manufacturing/orders/{o['id']}/release")
    with step("operation clock"):
        k = post(prod, "/manufacturing/clocks", dict(productionOrderId=wip["id"], workCentreId=WC["WC-ASSY"], activity="Run", operator="Kumaran Das"))
        post(prod, f"/manufacturing/clocks/{k['id']}/stop", dict(goodQuantity=2, scrapQuantity=0, reworkQuantity=0, shift="A"))
        post(prod, "/manufacturing/clocks", dict(productionOrderId=wip["id"], workCentreId=WC["WC-TEST"], activity="Run", operator="Ibrahim Khan"))
    with step("standard costs"):
        for c in ("FG-PUMP1", "FG-PUMP2", "FG-MOTOR3"):
            s = post(md, "/standard-costs/roll-up", dict(itemId=ITEM[c], bomId=BOM[c], effectiveFrom=month(0).isoformat(), lotSize=10))
            post(admin, f"/standard-costs/{s['id']}/release")
    with step("job work: sent out and received"):
        j = post(md, "/job-work", dict(branchId=HO, supplierId=SUPP["SUP-MACH"], sourceWarehouseId=WH["MAIN"], targetWarehouseId=WH["JOB"], finishedItemId=ITEM["RM-SHAFT"], plannedOutputQty=10, dispatchDate=day(0, 9), materialKind="Input", processingExpenseAccountId=A["5130"],
                                       lines=[dict(itemId=ITEM["RM-ROD"], quantity=12)]))
        post(md, f"/job-work/{j['id']}/dispatch", dict(dispatchDate=day(0, 9)))
        post(md, f"/job-work/{j['id']}/receive", dict(receiptDate=day(0, 16), receivedQuantity=9, scrapQuantity=1, processingCharges=540))
        j = post(md, "/job-work", dict(branchId=HO, supplierId=SUPP["SUP-MACH"], sourceWarehouseId=WH["MAIN"], targetWarehouseId=WH["JOB"], finishedItemId=ITEM["RM-SHAFT"], plannedOutputQty=8, dispatchDate=day(0, 20), materialKind="Input", processingExpenseAccountId=A["5130"],
                                       lines=[dict(itemId=ITEM["RM-ROD"], quantity=10)]))
        post(md, f"/job-work/{j['id']}/dispatch", dict(dispatchDate=day(0, 20)))

# ---------------------------------------------------------------- quality
with dept("Quality"):
    with step("final inspection of finished pumps"):
        o = next(x for x in reversed(DONE_ORDERS) if x["finishedCode"] == "FG-PUMP1")
        lot = post(qc, "/quality/lots", dict(origin="Final", itemId=ITEM["FG-PUMP1"], branchId=HO, productionOrderId=o["id"], quantity=o["completedQuantity"], sampleSize=3, inspectionDate=day(0, 16)))
        lot = get(qc, f"/quality/lots/{lot['id']}")
        put(qc, f"/quality/lots/{lot['id']}/results", dict(results=[dict(characteristicId=c["id"], measuredValue=31.5 if c["kind"] == "Measured" else None, passed=None if c["kind"] == "Measured" else True) for c in lot["characteristics"]]))
        post(qc, f"/quality/lots/{lot['id']}/decision", dict(acceptedQuantity=o["completedQuantity"], rejectedQuantity=0))
    with step("in-process inspection still open"):
        post(qc, "/quality/lots", dict(origin="InProcess", itemId=ITEM["FG-PUMP2"], branchId=HO, productionOrderId=wip["id"], quantity=6, sampleSize=2, inspectionDate=TODAY.isoformat(), characteristics=[dict(name="Winding resistance", kind="Measured", lowerLimit=3.0, upperLimit=3.6, unit="ohm")]))
    with step("NCR with corrective action, closed"):
        n = post(qc, "/quality/ncrs", dict(itemId=ITEM["RM-BEARING"], supplierId=SUPP["SUP-BEAR"], branchId=HO, quantity=4, reportedDate=day(-3, 7), title="Noisy bearings in lot", description="4 bearings rejected at incoming inspection", severity="Major"))
        put(qc, f"/quality/ncrs/{n['id']}", dict(description="4 bearings rejected at incoming inspection", severity="Major", disposition="ReturnToSupplier", rootCause="Grease contamination at supplier"))
        a = post(qc, f"/quality/ncrs/{n['id']}/actions", dict(kind="Corrective", description="Supplier to add sealed packing", owner="Anitha Selvam", dueDate=day(-2, 10)))
        aid = a["actions"][-1]["id"] if "actions" in a else a["id"]
        post(qc, f"/quality/ncrs/{n['id']}/actions/{aid}/complete", dict(outcome="Sealed packing received"))
        post(qc, f"/quality/ncrs/{n['id']}/close", dict(note="Verified on next lot"))
    with step("NCR still open"):
        n = post(qc, "/quality/ncrs", dict(itemId=ITEM["RM-CASTING"], supplierId=SUPP["SUP-CAST"], branchId=HO, quantity=2, reportedDate=day(0, 13), title="Blow holes in casting", severity="Minor"))
        post(qc, f"/quality/ncrs/{n['id']}/actions", dict(kind="Preventive", description="Add X-ray sample check", owner="Anitha Selvam", dueDate=ahead(14)))
    with step("customer complaint investigated"):
        c = post(qc, "/quality/complaints", dict(branchId=HO, party="Customer", customerId=CUST["CUS-GREEN"], itemId=ITEM["FG-PUMP2"], receivedDate=day(0, 8), title="Motor noise", description="Pump noisy at start", severity="Major", quantityAffected=1))
        post(qc, f"/quality/complaints/{c['id']}/investigate", dict(rootCause="Loose lamination"))
        post(qc, "/quality/complaints", dict(branchId=HO, party="Customer", customerId=CUST["CUS-MYS"], itemId=ITEM["TR-PANEL"], receivedDate=day(0, 22), title="Panel relay not tripping", description="One panel", severity="Minor", quantityAffected=1))

# ---------------------------------------------------------------- assets
ASSET = {}
with dept("Assets"):
    acct = dict(assetAccountId=A["1210"], accumulatedDepreciationAccountId=A["1220"], depreciationExpenseAccountId=A["5600"], disposalGainAccountId=A["4300"], disposalLossAccountId=A["5800"])
    with step("categories, assets and capitalisation"):
        cat = {}
        for code, name, method, life, wdv, tax in [("PLANT", "Plant and machinery", "StraightLine", 120, None, 15), ("COMP", "Computers", "WrittenDownValue", None, 40, 40), ("VEH", "Vehicles", "StraightLine", 96, None, 15)]:
            cat[code] = new(asset, "/asset-categories", code=code, name=name, defaultMethod=method, defaultUsefulLifeMonths=life, defaultWdvRate=wdv, defaultResidualPercent=5, taxHalfRateDaysThreshold=180, taxOpeningWdv=0, isActive=True,
                            taxRates=[dict(effectiveFrom=FIRST_FY.isoformat(), rate=tax)], **acct)
        for code, name, c, cost, n, d, loc, method, life, wdv in [
            ("PL-001", "Automatic winding machine", "PLANT", 1200000, -8, 5, "Winding shop", "StraightLine", 120, None), ("PL-002", "Hydraulic press 50 T", "PLANT", 850000, -8, 10, "Assembly shop", "StraightLine", 120, None),
            ("PL-003", "Pump test bench", "PLANT", 420000, -7, 8, "Test bay", "StraightLine", 120, None), ("CO-001", "Office computers (6)", "COMP", 310000, -6, 12, "Office", "WrittenDownValue", None, 40), ("VE-001", "Delivery van", "VEH", 780000, -5, 6, "Yard", "StraightLine", 96, None)]:
            ASSET[code] = new(asset, "/assets", branchId=HO, categoryId=cat[c], code=code, name=name, location=loc, serialNumber=f"SN-{code}", method=method, usefulLifeMonths=life, wdvRate=wdv, acquisitionDate=day(n, d))
            t = post(asset, f"/assets/{ASSET[code]}/transactions", dict(type="Capitalisation", date=day(n, d), amount=cost, creditAccountId=A["1121"], openingAccumulated=0))
            post(appr, f"/asset-transactions/{t['id']}/approve", {})
    for n in range(1 - MONTHS, 0):
        with step(f"depreciation {month(n):%b %Y}"):
            r = post(asset, "/depreciation-runs", dict(month=month(n).isoformat()))
            post(appr, f"/depreciation-runs/{r['id']}/post")
    with step("asset transfer waiting for approval"):
        post(asset, f"/assets/{ASSET['CO-001']}/transactions", dict(type="Transfer", date=TODAY.isoformat(), amount=0, toBranchId=BLR, clearingAccountId=A["1155"], toLocation="Depot office", openingAccumulated=0))
    with step("physical verification"):
        v = post(asset, "/asset-verifications", dict(branchId=HO, verificationDate=day(0, 18)))
        put(asset, f"/asset-verifications/{v['id']}/results", dict(lines=[dict(lineId=l["id"], result="Found", condition="Good", foundLocation=l.get("location") or "Shop") for l in v["lines"]]))
        post(asset, f"/asset-verifications/{v['id']}/complete")

# ---------------------------------------------------------------- maintenance
EQ = {}
with dept("Maintenance"):
    with step("equipment and plans"):
        for code, name, wc, crit, a in [("EQ-WIND", "Automatic winding machine", "WC-WIND", "High", "PL-001"), ("EQ-PRESS", "Hydraulic press 50 T", "WC-ASSY", "High", "PL-002"), ("EQ-TEST", "Pump test bench", "WC-TEST", "Medium", "PL-003")]:
            EQ[code] = new(maint, "/maintenance/equipment", code=code, name=name, branchId=HO, workCentreId=WC[wc], fixedAssetId=ASSET.get(a), location="Shop floor", manufacturer="Lakshmi Machine Tools", model="M-26", serialNo=f"SN-{a}", installedOn=day(-8, 10), criticality=crit, isActive=True)
            post(maint, "/maintenance/plans", dict(equipmentId=EQ[code], name=f"Quarterly service - {name}", intervalDays=90, tasks="Oil, belts, electrical check", lastDoneDate=day(-3, 5), isActive=True))
        post(maint, f"/maintenance/plans/generate?asOf={TODAY}&lookAheadDays=15")
    for n, eqp, down, what in [(-6, "EQ-WIND", 180, "Belt changed"), (-4, "EQ-PRESS", 240, "Hydraulic seal replaced"), (-2, "EQ-WIND", 95, "Sensor cleaned"), (-1, "EQ-TEST", 60, "Valve replaced")]:
        with step(f"breakdown {eqp} {month(n):%b %Y}"):
            w = post(maint, "/maintenance/work-orders", dict(equipmentId=EQ[eqp], type="Breakdown", priority="High", description=what, plannedDate=day(n, 11), breakdownAt=f"{day(n, 11)}T05:30:00Z", assignedTo="Prabhu Raj"))
            post(maint, f"/maintenance/work-orders/{w['id']}/start")
            if n in (-6, -1):
                adjust("Issue", "MAIN", day(n, 11), [dict(itemId=ITEM["SP-BELT" if n == -6 else "SP-OIL"], quantity=2, serialNos=[], fromBlocked=False)], "Spares for breakdown", api=maint, maintenanceWorkOrderId=w["id"], offsetAccountId=A["5650"])
            post(maint, f"/maintenance/work-orders/{w['id']}/complete", dict(completedDate=day(n, 11), downtimeMinutes=down, labourHours=round(down / 60, 1), partsCost=1500, workDone=what))
            if n == -4:
                with dept("Finance"):
                    post(acc, f"/maintenance/work-orders/{w['id']}/cost-journal", dict(journalDate=day(n, 12), expenseAccountId=A["5650"], costCentreId=CC["CC-ASSY"], includeOutsideCost=True, outsideCreditAccountId=A["2150"]))
    with step("open work order and a request"):
        post(maint, "/maintenance/work-orders", dict(equipmentId=EQ["EQ-PRESS"], type="Corrective", priority="Normal", description="Pressure gauge drift", plannedDate=ahead(3), assignedTo="Prabhu Raj"))
        q = post(prod, "/maintenance/requests", dict(equipmentId=EQ["EQ-TEST"], problem="Flow meter reading unstable", priority="High"))
        post(maint, f"/maintenance/requests/{q['id']}/approve", dict(priority="High", plannedDate=ahead(1), assignedTo="Prabhu Raj"))
        post(prod, "/maintenance/requests", dict(equipmentId=EQ["EQ-WIND"], problem="Tension arm makes noise", priority="Normal"))

# ---------------------------------------------------------------- logistics
with dept("Logistics"):
    CAR = {}
    with step("carriers and vehicles"):
        for code, name, mode in [("KRS", "KRS Roadlines", "Road"), ("FASTC", "Fast Courier", "Courier")]:
            CAR[code] = new(ship, "/transport/carriers", code=code, name=name, mode=mode, phone="9843200000", isActive=True)
        van = new(ship, "/transport/vehicles", registrationNo="TN38AB1234", vehicleType="Van", capacityKg=1500, ownFleet=True, driverName="Ganesh", driverPhone="9843300000", permitExpiry=ahead(200), insuranceExpiry=ahead(25), fitnessExpiry=ahead(300), status="Active")
        new(ship, "/transport/vehicles", registrationNo="TN37CD5678", vehicleType="Lorry", capacityKg=9000, ownFleet=False, carrierId=CAR["KRS"], status="Active")
    for i, (dl, c, n) in enumerate([x for x in DELIVERIES if x[2] >= -3 and x[1] in ("CUS-MYS", "CUS-KER")]):
        with step(f"shipment {c} {month(n):%b %Y}"):
            date = dl["deliveryDate"]
            sh = post(ship, "/transport/shipments", dict(branchId=HO, carrierId=CAR["KRS"], plannedDate=date, expectedDeliveryDate=(dt.date.fromisoformat(date) + dt.timedelta(days=2)).isoformat(), vehicleNumber="TN37CD5678", driverName="Siva", driverPhone="9843400000",
                                                         lrNumber=f"LR{700 + i}", freightAmount=3200 + 150 * i, freightTerms="Paid", deliveryIds=[dl["id"]]))
            post(ship, f"/transport/shipments/{sh['id']}/dispatch")
            if dl is not DELIVERIES[-1][0]:  # the newest one is still on the road
                post(ship, f"/transport/shipments/{sh['id']}/deliver", dict(deliveredOn=min((dt.date.fromisoformat(date) + dt.timedelta(days=2 + i % 2)), TODAY).isoformat(), receivedBy="Site in-charge"))
    with step("trip sheets"):
        for d, km, fuel in [(6, 180, 2100), (13, 240, 2800)]:
            t = post(ship, "/transport/trips", dict(branchId=HO, vehicleId=van, driverName="Ganesh", driverPhone="9843300000", plannedDate=day(0, d), origin="Coimbatore", destination="Erode", routeStops="Tiruppur", odometerStart=42000 + d * 20, shipmentIds=[]))
            post(ship, f"/transport/trips/{t['id']}/dispatch", dict(odometerStart=42000 + d * 20))
            post(ship, f"/transport/trips/{t['id']}/complete", dict(odometerEnd=42000 + d * 20 + km, fuelCost=fuel, tollAndOtherCost=340))
        post(ship, "/transport/trips", dict(branchId=HO, vehicleId=van, driverName="Ganesh", plannedDate=ahead(2), origin="Coimbatore", destination="Salem", shipmentIds=[]))
    with step("pick list for an open delivery"):
        so = next(s for s in rows(get(sell, "/sales-orders?pageSize=100")) if s["status"] == "Approved" and s["customerId"] == CUST["CUS-ANNAI"])
        d = deliver(get(sell, f"/sales-orders/{so['id']}"), day(0, 23), dispatch=False)
        post(ship, f"/deliveries/{d['id']}/pick-list")

# ---------------------------------------------------------------- HR, attendance and payroll
with dept("HR"):
    with step("calendar, shifts and leave types"):
        put(hr, "/hr-settings", dict(weeklyOffDays=["Sunday"], unmarkedAttendance="Present"))
        for date, name in [(f"{y}-{md_}", nm) for y in {START.year, TODAY.year} for md_, nm in [("01-26", "Republic Day"), ("05-01", "May Day"), ("08-15", "Independence Day"), ("10-02", "Gandhi Jayanti"), ("12-25", "Christmas")]]:
            post(hr, "/holidays", dict(date=date, name=name))
        LV = {c: new(hr, "/leave-types", code=c, name=n, isPaid=paid, allowHalfDay=True, countNonWorkingDays=False, allowNegativeBalance=False, isActive=True) for c, n, paid in [("CL", "Casual leave", True), ("EL", "Earned leave", True), ("LOP", "Loss of pay", False)]}
        for e in EMP.values():
            for c, days in [("CL", 8), ("EL", 12)]:
                post(hr, "/leave-credits", dict(employeeId=e, leaveTypeId=LV[c], date=day(-6, 1), kind="Allocation", days=days))
        SH = {c: new(hr, "/workforce/shifts", code=c, name=n, startTime=a, endTime=b, breakMinutes=30, isActive=True) for c, n, a, b in [("A", "Morning", "06:00:00", "14:00:00"), ("B", "Evening", "14:00:00", "22:00:00"), ("G", "General", "09:00:00", "17:30:00")]}
        for i, e in enumerate(EMP.values()):
            post(hr, "/workforce/shift-assignments", dict(employeeId=e, shiftId=SH["A" if i in (5, 7) else "B" if i in (6, 11) else "G"], fromDate=day(-6, 1)))
    with step("leave applications"):
        for i, (code, n, d, days, state) in enumerate([("E006", -4, 9, 2, "ok"), ("E002", -2, 14, 1, "ok"), ("E009", -1, 18, 3, "ok"), ("E005", 0, 21, 1, "no"), ("E003", 0, 28, 1, "open"), ("E010", 0, 29, 1, "open")]):
            first = dt.date.fromisoformat(day(n, d)) if state != "open" else TODAY + dt.timedelta(days=4 + i)
            first += dt.timedelta(days=1 if first.weekday() == 6 else 0)
            lv = post(hr, "/leave-applications", dict(employeeId=EMP[code], leaveTypeId=LV["CL"], fromDate=first.isoformat(), toDate=(first + dt.timedelta(days=days - 1)).isoformat(), halfDayStart=False, halfDayEnd=False, reason="Family function"))
            if state != "open":
                post(md, f"/leave-applications/{lv['id']}/{'approve' if state == 'ok' else 'reject'}", dict(note="Month-end closing" if state == "no" else None))
with dept("Payroll"):
    PAYC = {}
    with step("pay components, settings and salaries"):
        put(pay, "/payroll-settings", dict(salaryPayableAccountId=A["2140"], employeeAdvanceAccountId=A["1150"]))
        frm = month(-6).isoformat()

        def comp(code, name, kind, calc, order_, base=(), rate=None, slabs=(), **r):
            earn = kind == "Earning"
            PAYC[code] = new(pay, "/pay-components", code=code, name=name, kind=kind, calculation=calc, prorate=True, roundToRupee=True, displayOrder=order_, isActive=True, expenseAccountId=A["5300"] if earn else A["5310"] if kind == "EmployerContribution" else None,
                             payableAccountId=None if earn else A["2155"], baseComponentIds=[PAYC[b] for b in base], rates=[dict(effectiveFrom=frm, rate=rate, **r)] if rate else [], slabs=[dict(effectiveFrom=frm, **s) for s in slabs])
        comp("BASIC", "Basic pay", "Earning", "Fixed", 1)
        comp("HRA", "House rent allowance", "Earning", "Fixed", 2)
        comp("SPL", "Special allowance", "Earning", "Fixed", 3)
        comp("PF", "Provident fund", "Deduction", "PercentOfBase", 4, ["BASIC"], 12, baseCeiling=15000)
        comp("ESI", "Employee state insurance", "Deduction", "PercentOfBase", 5, ["BASIC", "HRA", "SPL"], 0.75, eligibleGrossLimit=21000)
        comp("PT", "Professional tax", "Deduction", "Slab", 6, slabs=[dict(minGross=0, maxGross=20999.99, amount=0), dict(minGross=21000, amount=208)])
        comp("EPS", "Employer pension", "EmployerContribution", "PercentOfBase", 7, ["BASIC"], 8.33, baseCeiling=15000)
        comp("EPF", "Employer PF", "EmployerContribution", "PercentOfBase", 8, ["BASIC"], 3.67, baseCeiling=15000)
        comp("ESIER", "Employer ESI", "EmployerContribution", "PercentOfBase", 9, ["BASIC", "HRA", "SPL"], 3.25, eligibleGrossLimit=21000)
        put(pay, "/statutory-return-settings", dict(epfWageComponentIds=[PAYC["BASIC"]], epfEmployeeComponentId=PAYC["PF"], epsComponentId=PAYC["EPS"], epfEmployerComponentId=PAYC["EPF"], pensionWageCeiling=15000, esiWageComponentIds=[PAYC[c] for c in ("BASIC", "HRA", "SPL")], esiEmployeeComponentId=PAYC["ESI"], esiEmployerComponentId=PAYC["ESIER"]))
        for i, (code, e) in enumerate(EMP.items()):
            basic = [42000, 38000, 26000, 24000, 25000, 14000, 14000, 17000, 18000, 21000, 19000, 13000][i]
            post(pay, f"/employees/{e}/salary", dict(effectiveFrom=frm, lines=[dict(componentId=PAYC["BASIC"], amount=basic), dict(componentId=PAYC["HRA"], amount=basic * 0.4), dict(componentId=PAYC["SPL"], amount=basic * 0.1)] + [dict(componentId=PAYC[c], amount=None) for c in ("PF", "ESI", "PT", "EPS", "EPF", "ESIER")]))
    with step("salary advance and reimbursement claims"):
        a = post(pay, "/employee-advances", dict(employeeId=EMP["E008"], advanceDate=day(-4, 5), amount=15000, paidFromAccountId=A["1121"], monthlyRecovery=3000, recoverFrom=month(-3).isoformat()))
        post(appr, f"/employee-advances/{a['id']}/approve", {})
        for code, n, amt, what, ok in [("E002", -2, 4200, "Client visit, Mysuru", True), ("E010", -1, 3100, "Dealer meet travel", True), ("E002", 0, 1850, "Taxi and food", False)]:
            c = post(pay, "/reimbursements", dict(employeeId=EMP[code], claimDate=day(n, 15), description=what, amount=amt, expenseAccountId=A["5800"]))
            if ok:
                post(appr, f"/reimbursements/{c['id']}/approve", {})
    for n in range(-6, 1):
        with step(f"attendance and payroll {month(n):%b %Y}"):
            marks = []
            for i, e in enumerate(EMP.values()):
                d = dt.date.fromisoformat(day(n, 4 + (i * 5 + n) % 14))
                if i % 4 == abs(n) % 4 and d.weekday() != 6:
                    marks.append(dict(employeeId=e, date=d.isoformat(), status="Absent" if i % 3 == 0 else "HalfDay"))
            if marks:
                post(hr, "/attendance", dict(marks=marks))
            if n == 0:
                continue  # the current month is still open
            post(hr, f"/attendance/months/{month(n)}/lock")
            r = post(pay, "/payroll-runs", dict(month=month(n).isoformat()))
            post(pay, f"/payroll-runs/{r['id']}/submit")
            post(appr, f"/payroll-runs/{r['id']}/approve")
            post(pay, f"/payroll-runs/{r['id']}/payments", dict(paymentDate=day(n + 1, 2), paidFromAccountId=A["1121"], employeeIds=None, reference=f"SAL-{month(n):%m%y}"))
    with step("gratuity and leave provisions"):
        rule = dict(isActive=True, divisor=26, yearsBasis="Completed", roundUpMonths=0, componentIds=[PAYC["BASIC"]], expenseAccountId=A["5320"], notes="Demo rule")
        put(pay, "/provision-rules/Gratuity", dict(rule, daysPerYear=15, eligibilityYears=5, provideBeforeEligibility=True, provisionAccountId=A["2145"]))
        put(pay, "/provision-rules/LeaveEncashment", dict(rule, daysPerYear=0, divisor=30, eligibilityYears=0, provideBeforeEligibility=False, yearsBasis="Exact", leaveTypeId=LV["EL"], maxDays=30, provisionAccountId=A["2146"]))
        for kind in ("Gratuity", "LeaveEncashment"):
            r = post(pay, "/provision-runs", dict(kind=kind, asOf=(month(0) - dt.timedelta(days=1)).isoformat()))
            post(appr, f"/provision-runs/{r['id']}/post")
with dept("HR"):
    with step("recruitment"):
        r = post(hr, "/recruitment/requisitions", dict(branchId=HO, code="REQ-01", title="Winding technician", departmentId=DEP["PRD"], designationId=DES["TECH"], openings=2, employmentType="Permanent", budgetCtcMin=240000, budgetCtcMax=320000, targetJoinDate=ahead(30), justification="Second shift", jobDescription="Stator winding"))
        post(hr, f"/recruitment/requisitions/{r['id']}/submit")
        post(md, f"/recruitment/requisitions/{r['id']}/approve")
        for i, (name, stages) in enumerate([("Vimal Raj", ["Screening", "Interview", "Offer"]), ("Sneha Pandian", ["Screening", "Interview"]), ("Gokul Nathan", ["Screening"]), ("Farida Begum", []), ("Hari Krishnan", ["Screening", "Interview", "Offer", "Hired"])]):
            c = post(hr, "/recruitment/candidates", dict(requisitionId=r["id"], candidateName=name, email=f"cand{i}@mail.example.com", phone=f"97890{i:05d}", source="Referral", experienceYears=2 + i, expectedCtc=280000))
            for s in stages:
                if s == "Hired":
                    post(hr, f"/recruitment/candidates/{c['id']}/convert", dict(employeeCode="E013", branchId=HO, departmentId=DEP["PRD"], designationId=DES["TECH"], employmentType="Probation", dateOfJoining=day(0, 15), workEmail=f"hari.e013@{DOMAIN}"))
                else:
                    post(hr, f"/recruitment/candidates/{c['id']}/stage", dict(stage=s, interviewAt=f"{day(0, 10)}T06:00:00Z" if s == "Interview" else None, interviewerName="Bala Ganesan" if s == "Interview" else None, interviewRating=4 if s == "Interview" else None, interviewFeedback="Good hand skill" if s == "Interview" else None,
                                                                              offeredCtc=290000 if s == "Offer" else None, offeredJoinDate=day(0, 15) if s == "Offer" else None))
    with step("performance reviews"):
        cy = new(hr, "/performance/cycles", code="H1", name="Half-year review", periodStart=month(-8).isoformat(), periodEnd=day(-3, 30))
        post(hr, f"/performance/cycles/{cy}/activate")
        for code, rating in [("E006", 4), ("E007", 5), ("E003", None)]:
            rv = post(hr, "/performance/reviews", dict(cycleId=cy, employeeId=EMP[code], reviewerEmployeeId=EMP["E001"], openSelfReview=True, goals=[dict(title="Output per shift", metric="Units", weightPercent=60), dict(title="Zero safety lapses", metric="Count", weightPercent=40)]))
            if rating:
                gs = get(hr, f"/performance/reviews/{rv['id']}")["goals"]
                post(hr, f"/performance/reviews/{rv['id']}/self-assessment", dict(selfRating=rating, selfComments="Met the plan", goalScores=[dict(goalId=g["id"], score=rating) for g in gs]))
                post(hr, f"/performance/reviews/{rv['id']}/manager-review", dict(managerRating=rating, finalRating=rating, managerComments="Reliable", developmentPlan="Train on test bench", goalScores=[dict(goalId=g["id"], score=rating) for g in gs]))
    with step("training"):
        TR = {c: new(hr, "/workforce/courses", code=c, name=n, validityMonths=v, isActive=True, isSafety=s) for c, n, v, s in [("FIRE", "Fire safety drill", 12, True), ("CRANE", "Lifting tackle handling", 6, True), ("5S", "5S workplace", None, False)]}
        for i, (code, e) in enumerate(list(EMP.items())[:9]):
            post(hr, "/workforce/training", dict(employeeId=e, courseId=TR[["FIRE", "CRANE", "5S"][i % 3]], completedOn=day(-5 if i % 3 != 1 else -6, 12), passed=True, trainer="Vignesh Kannan", certificateNo=f"TC-{i + 1:03d}"))
    with step("employee self-service"):
        put(hr, f"/ess/employees/{EMP['E005']}/link-user", dict(userId=acc.uid))
        put(hr, f"/ess/employees/{EMP['E002']}/link-user", dict(userId=sell.uid))
        post(sell, "/ess/leave", dict(leaveTypeId=LV["CL"], fromDate=ahead(12), toDate=ahead(12), halfDayStart=False, halfDayEnd=False, reason="Personal work"))
        post(sell, "/ess/reimbursements", dict(claimDate=day(0, 20), description="Dealer visit fuel", amount=950))
    with step("exit and full and final settlement"):
        e = EMP["E011"]
        post(hr, f"/employees/{e}/exit", dict(exitDate=day(0, 20), reason="Resignation", notes="Relocating"))
        f = post(pay, "/final-settlements", dict(employeeId=e, settlementDate=day(0, 22), salaryDays=dt.date.fromisoformat(day(0, 20)).day, otherLines=[]))
        post(pay, f"/final-settlements/{f['id']}/submit")
        post(appr, f"/final-settlements/{f['id']}/approve")

# ---------------------------------------------------------------- CRM and service
with dept("CRM"):
    with step("campaign, leads and activities"):
        cp = new(sell, "/crm/campaigns", name="Agri Intex 2026", code="AGRI26", channel="Exhibition", audienceSegment="Farm dealers", startDate=month(-3).isoformat(), endDate=ahead(30), budget=150000, actualSpend=65000, status="Active")
        for i, (nm, stage, val, prob) in enumerate([("Bhavani Farms", "New", 120000, 10), ("Cauvery Irrigation", "Contacted", 250000, 25), ("Nilgiri Estates", "Qualified", 400000, 50), ("Palani Pumps", "Proposal", 300000, 70), ("Theni Agro", "Won", 180000, 100), ("Karur Textiles", "Lost", 220000, 0)]):
            ld = post(sell, "/crm/leads", dict(name=nm, code=f"LD-{i + 1:02d}", companyName=nm, contactName="Purchase head", email=f"lead{i}@mail.example.com", phone=f"98420{i:05d}", stateCode="33", source="Exhibition", stage=stage, expectedValue=val, probabilityPercent=prob, expectedCloseDate=ahead(20 + i), salespersonId=SP["SP1"], lostReason="Price" if stage == "Lost" else None))
            post(sell, f"/crm/leads/{ld['id']}/activities", dict(kind="Call", summary="First call done", nextFollowUp=ahead(3 + i) if stage not in ("Won", "Lost") else None))
            post(sell, f"/crm/leads/{ld['id']}/campaign", dict(campaignId=cp))
            if stage == "Won":
                post(sell, f"/crm/leads/{ld['id']}/convert", dict(customerCode="CUS-THENI"))
    with step("contacts and customer activities"):
        for c, nm in [("CUS-ANNAI", "Saravanan"), ("CUS-MYS", "Chandrashekar"), ("CUS-GREEN", "Yamuna")]:
            ct = new(sell, "/crm/contacts", customerId=CUST[c], name=nm, designation="Purchase manager", email=f"{nm.lower()}@mail.example.com", phone="9842211111", isPrimary=True, isActive=True)
            post(sell, "/crm/activities", dict(customerId=CUST[c], contactId=ct, kind="Visit", activityAt=f"{day(0, 11)}T05:00:00Z", subject="Stock review", notes="Wants faster delivery", followUpOn=ahead(5)))
    with step("service contracts and tickets"):
        sc = post(sell, "/service-contracts", dict(branchId=HO, customerId=CUST["CUS-SRV"], kind="Amc", startDate=day(-2, 1), endDate=ahead(25), contractValue=48000, visitsIncluded=4, responseHours=24, items=[dict(itemId=ITEM["FG-MOTOR3"])]))
        post(appr, f"/service-contracts/{sc['id']}/activate")
        for c, subj, pr, st in [("CUS-SRV", "Motor trips on load", "High", "InProgress"), ("CUS-GREEN", "Pump noisy", "Medium", "Open"), ("CUS-MYS", "Panel lamp fused", "Low", "Resolved")]:
            post(sell, "/crm/tickets", dict(customerId=CUST[c], subject=subj, openedOn=day(0, 12), priority=pr, status=st, dueOn=ahead(4), description=subj, itemId=ITEM["FG-MOTOR3"] if c == "CUS-SRV" else None, resolvedOn=day(0, 14) if st == "Resolved" else None, resolutionNotes="Lamp replaced" if st == "Resolved" else None, serviceContractId=sc["id"] if c == "CUS-SRV" else None))

# ---------------------------------------------------------------- projects
with dept("Projects"):
    with step("projects, WBS, tasks, risks"):
        cc = new(admin, "/cost-centres", code="CC-PRJ1", name="Lift irrigation project", isProfitCentre=False, isActive=True, profitCentreId=PC["PC-SVC"])
        pr = new(md, "/projects", name="Bhavani lift irrigation scheme", code="PRJ-01", branchId=HO, customerId=CUST["CUS-SRV"], costCentreId=cc, status="Active", startDate=month(-3).isoformat(), targetEndDate=ahead(75), contractValue=1800000, budgetCost=1250000)
        new(md, "/projects", name="Solar pump pilot", code="PRJ-02", branchId=HO, customerId=CUST["CUS-GREEN"], status="Planned", startDate=ahead(20), targetEndDate=ahead(120), contractValue=600000, budgetCost=430000)
        for t, d, amt, done in [("Survey and design", day(-2, 15), 360000, True), ("Pump house erection", ahead(20), 900000, False), ("Commissioning", ahead(70), 540000, False)]:
            post(md, f"/projects/{pr}/milestones", dict(title=t, dueDate=d, billingAmount=amt, isCompleted=done, completedOn=d if done else None))
        W = {}
        for c, nm, h, b in [("1", "Design", 120, 200000), ("2", "Erection", 400, 800000), ("3", "Commissioning", 100, 250000)]:
            x = post(md, f"/projects/{pr}/wbs", dict(code=c, name=nm, budgetHours=h, budgetCost=b, isActive=True))
            W[c] = x["id"] if "id" in x else next(e["id"] for e in (x.get("elements") or x.get("rows")) if e["code"] == c)
        for t, w, who, hrs, act, pc, st in [("Site survey", "1", "E003", 40, 42, 100, "Completed"), ("Foundation drawing", "1", "E003", 60, 50, 80, "InProgress"), ("Pipe laying", "2", "E008", 200, 30, 15, "InProgress"), ("Panel wiring", "2", "E004", 80, 0, 0, "Todo")]:
            post(md, f"/projects/{pr}/tasks", dict(title=t, wbsElementId=W[w], assigneeEmployeeId=EMP[who], startDate=day(-2, 1), dueDate=ahead(15), plannedHours=hrs, actualHours=act, percentComplete=pc, priority="High", status=st))
        post(md, f"/projects/{pr}/risks", dict(title="Rain delays pipe laying", kind="Risk", severity="High", likelihood=3, mitigationPlan="Finish trench first", ownerEmployeeId=EMP["E008"], dueDate=ahead(20), status="Mitigating"))
        post(md, f"/projects/{pr}/risks", dict(title="EB connection pending", kind="Issue", severity="Critical", likelihood=5, ownerEmployeeId=EMP["E002"], dueDate=ahead(10), status="Open"))
        for who, role, pct in [("E008", "Site technician", 60), ("E003", "Design engineer", 40)]:
            post(md, f"/projects/{pr}/allocations", dict(employeeId=EMP[who], role=role, fromDate=day(-1, 1), toDate=ahead(40), percent=pct))
    with step("project cost and timesheets"):
        with dept("Finance"):
            journal(day(-1, 16), "Pipes and fittings for project", L("5200", 210000, costCentreId=cc), L("1121", 0, 210000))
        for who, rate in [("E008", 180), ("E003", 260)]:
            post(pay, f"/workforce/employees/{EMP[who]}/cost-rates", dict(effectiveFrom=month(-6).isoformat(), ratePerHour=rate))
        monday = TODAY - dt.timedelta(days=TODAY.weekday() + 7)
        for who, w, ok in [("E008", "2", True), ("E003", "1", False)]:
            s = put(hr, "/workforce/timesheets", dict(employeeId=EMP[who], weekStart=monday.isoformat(), entries=[dict(workDate=(monday + dt.timedelta(days=i)).isoformat(), projectId=pr, wbsElementId=W[w], hours=7.5, description="Site work") for i in range(5)]))
            post(hr, f"/workforce/timesheets/{s['id']}/submit")
            if ok:
                post(md, f"/workforce/timesheets/{s['id']}/approve", {})

# ---------------------------------------------------------------- engineering (PLM)
with dept("Engineering"):
    with step("change request to change order"):
        rq = post(eng, "/engineering-changes/requests", dict(branchId=HO, itemId=ITEM["FG-PUMP2"], bomId=BOM["FG-PUMP2"], title="Reduce copper weight", problem="Copper cost is up", proposedChange="Use 1.85 kg winding", priority="Normal"))
        post(eng, f"/engineering-changes/requests/{rq['id']}/submit")
        post(md, f"/engineering-changes/requests/{rq['id']}/accept", {})
        b = get(md, f"/manufacturing/boms/{BOM['FG-PUMP2']}")
        lines = [dict(componentItemId=l["componentItemId"], quantity=1.85 if l["componentItemId"] == ITEM["RM-COPPER"] else l["quantity"], scrapPercent=l["scrapPercent"]) for l in b["lines"]]
        ec = post(eng, "/engineering-changes", dict(branchId=HO, bomId=BOM["FG-PUMP2"], title="Copper 1.92 to 1.85 kg", reason="Cost reduction", priority="Normal", effectiveDate=TODAY.isoformat(), proposedOutputQuantity=1, lines=lines))
        post(eng, f"/engineering-changes/requests/{rq['id']}/link", dict(engineeringChangeId=ec["id"]))
        post(eng, f"/engineering-changes/{ec['id']}/submit")
        post(md, f"/engineering-changes/{ec['id']}/approve", {})
        post(eng, f"/engineering-changes/{ec['id']}/implement")
    with step("change request still in review"):
        rq = post(eng, "/engineering-changes/requests", dict(branchId=HO, itemId=ITEM["FG-MOTOR3"], title="Double-sealed bearing", problem="Dust entry in rice mills", proposedChange="Use 6205-2RS", priority="Urgent"))
        post(eng, f"/engineering-changes/requests/{rq['id']}/submit")
    pdf = base64.b64encode(b"%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n").decode()
    DOCS = {}
    with step("drawing and released design"):
        d = post(eng, "/documents", dict(docNumber="DRG-PUMP1-01", title="1 HP pump assembly drawing", category="Engineering", tags="drawing", accessScope="Company", linkedEntityType="Item", linkedEntityId=ITEM["FG-PUMP1"], fileName="pump1.pdf", contentType="application/pdf", contentBase64=pdf, revisionNotes="First issue"))
        DOCS["drawing"] = d["id"]
        post(eng, f"/documents/{d['id']}/submit")
        post(md, f"/documents/{d['id']}/approve", dict(notes="Released"))
        g = post(eng, "/engineering-changes/designs", dict(itemId=ITEM["FG-PUMP1"], title="1 HP pump design", specification="Head 32 m, discharge 110 lpm", documentIds=[d["id"]]))
        post(eng, f"/engineering-changes/designs/{g['id']}/submit")
        post(md, f"/engineering-changes/designs/{g['id']}/release", {})

# ---------------------------------------------------------------- documents
with dept("Documents"):
    for api, num, title, cat, exp, ok in [(qc, "QMS-001", "Quality manual", "Quality", 300, True), (hr, "HR-POL-01", "Leave policy", "Hr", None, True), (ehs, "EHS-LIC-01", "Factory licence", "Ehs", 25, True), (acc, "FIN-CON-01", "Term loan agreement", "Finance", 400, False)]:
        with step(title):
            d = post(api, "/documents", dict(docNumber=num, title=title, category=cat, accessScope="Company", expiryDate=ahead(exp) if exp else None, fileName=f"{num}.pdf", contentType="application/pdf", contentBase64=pdf, revisionNotes="First issue"))
            post(api, f"/documents/{d['id']}/submit")
            if ok:
                post(md, f"/documents/{d['id']}/approve", dict(notes="Approved"))

# ---------------------------------------------------------------- safety (EHS)
with dept("Safety"):
    with step("incidents and actions"):
        i1 = post(ehs, "/ehs/incidents", dict(branchId=HO, kind="Injury", severity="Moderate", occurredAt=f"{day(-3, 12)}T05:15:00Z", reportedDate=day(-3, 12), title="Finger cut at press", description="Cut while changing die", location="Assembly shop", immediateAction="First aid", employeeId=EMP["E007"], equipmentId=EQ["EQ-PRESS"], injuryNature="Cut", bodyPart="Finger", lostTime=True, lostDays=2, reportable=False))
        put(ehs, f"/ehs/incidents/{i1['id']}/investigation", dict(rootCause="Guard removed during die change"))
        x = post(ehs, f"/ehs/incidents/{i1['id']}/actions", dict(description="Fit interlocked guard", owner="Prabhu Raj", dueDate=ahead(7)))
        aid = x["actions"][-1]["id"] if "actions" in x else x["id"]
        post(ehs, f"/ehs/actions/{aid}/done", dict(outcome="Guard fitted and tested"))
        post(ehshead, f"/ehs/incidents/{i1['id']}/close", dict(note="Checked on the floor"))
        i2 = post(ehs, "/ehs/incidents", dict(branchId=HO, kind="NearMiss", severity="Minor", occurredAt=f"{day(0, 14)}T09:00:00Z", reportedDate=day(0, 14), title="Oil spill near test bench", description="Operator slipped, no injury", location="Test bay", immediateAction="Cleaned", lostTime=False, lostDays=0, reportable=False))
        post(ehs, f"/ehs/incidents/{i2['id']}/actions", dict(description="Drip tray under valve", owner="Prabhu Raj", dueDate=ahead(5)))
    with step("permits to work"):
        for kind, loc, ok in [("HotWork", "Yard shed", True), ("Electrical", "Panel room", False)]:
            p = post(ehs, "/ehs/permits", dict(branchId=HO, kind=kind, location=loc, description="Welding of rack" if ok else "Busbar tightening", hazards="Fire, burns" if ok else "Shock", precautions="Extinguisher, fire watch" if ok else "Isolation and lock-out", workers="Prabhu Raj, Ibrahim Khan",
                                               validFrom=(dt.datetime.now(dt.timezone.utc) - dt.timedelta(hours=1)).isoformat(), validTo=(dt.datetime.now(dt.timezone.utc) + dt.timedelta(hours=7)).isoformat()))
            post(ehs, f"/ehs/permits/{p['id']}/request")
            if ok:
                post(ehshead, f"/ehs/permits/{p['id']}/approve", {})
    with step("safety inspection"):
        cl = new(ehs, "/ehs/checklists", code="FIRE-M", name="Monthly fire check", isActive=True, items=["Extinguishers in place", "Exits clear", "Alarm tested"])
        s = post(ehs, "/ehs/inspections", dict(branchId=HO, checklistId=cl, inspectionDate=day(0, 9), area="Assembly shop", inspector="Vignesh Kannan"))
        put(ehs, f"/ehs/inspections/{s['id']}/results", dict(items=[dict(lineNo=1, result="Pass"), dict(lineNo=2, result="Fail", remarks="Cartons at exit 2"), dict(lineNo=3, result="Pass")]))
        post(ehs, f"/ehs/inspections/{s['id']}/complete", dict(actionOwner="Joseph Xavier", actionDueDate=ahead(3)))
    with step("environment readings"):
        for code, nm, cat_, unit, hi, vals in [("NOISE", "Shop floor noise", "Noise", "dB(A)", 85, [78, 81, 80, 87]), ("TDS-W", "Waste water TDS", "Water", "mg/l", 2100, [1650, 1720, 1800, 1760])]:
            pm = new(ehs, "/ehs/parameters", branchId=HO, code=code, name=nm, category=cat_, unit=unit, upperLimit=hi, isActive=True)
            for n, v in zip(range(-3, 1), vals):
                post(ehs, "/ehs/readings", dict(parameterId=pm, readingDate=day(n, 15), value=v, location="Assembly shop"))
    with step("risk assessment"):
        r = post(ehs, "/ehs/risk-assessments", dict(branchId=HO, activity="Die change on hydraulic press", area="Assembly shop", team="Production, Maintenance, Safety", assessedOn=day(-1, 6), reviewDue=ahead(330), lines=[
            dict(hazard="Moving ram", consequence="Crush injury", existingControls="Two-hand switch", likelihood=3, severity=5, additionalControls="Interlocked guard", residualLikelihood=1, residualSeverity=5, owner="Prabhu Raj", targetDate=ahead(10))]))
        post(ehs, f"/ehs/risk-assessments/{r['id']}/submit")
        post(ehshead, f"/ehs/risk-assessments/{r['id']}/approve")

# ---------------------------------------------------------------- bank reconciliation, tasks, reports
with dept("Finance"):
    with step("bank statement for last month, matched"):
        first, last = month(-1), month(0) - dt.timedelta(days=1)
        ws = get(acc, f"/bank/accounts/{A['1121']}/workspace?from={first}&to={last}")
        book = next(v for k_, v in ws.items() if isinstance(v, list) and "book" in k_.lower())
        out, closing = ["Date,Narration,Ref,Withdrawal,Deposit"], 412.0
        for b in book[: max(5, len(book) - 2)]:  # two entries are left for the user to look at
            when = b.get("date") or b.get("entryDate") or b.get("journalDate")
            debit, credit = b.get("debit") or 0, b.get("credit") or 0
            if not debit and not credit:
                debit, credit = max(b["amount"], 0), max(-b["amount"], 0)
            closing += debit - credit
            out.append(f"{dt.date.fromisoformat(when):%d/%m/%Y},{(b.get('narration') or b.get('description') or 'Entry').replace(',', ' ')},{b.get('reference') or ''},{credit or ''},{debit or ''}")
        out.append(f"{last:%d/%m/%Y},Interest credited,,,412.00")
        post(acc, "/bank/statements", dict(bankAccountId=A["1121"], fileName="statement.csv", csv="\n".join(out) + "\n", openingBalance=0, closingBalance=round(closing, 2), mapping=dict(dateColumn=0, descriptionColumn=1, referenceColumn=2, withdrawalColumn=3, depositColumn=4, dateFormat="dd/MM/yyyy", hasHeader=True, skipRows=0)))
        sug = rows(get(acc, f"/bank/accounts/{A['1121']}/suggestions?from={first}&to={last}"))
        post(acc, "/bank/matches/accept", dict(bankAccountId=A["1121"], pairs=[dict(statementLineId=x["statementLineId"], journalLineId=x["journalLineId"]) for x in sug]))
with dept("Overview"):
    with step("personal tasks, KPI board and saved report"):
        post(md, "/my-tasks", dict(title="Call Periyar Pump House about dues", assignedToUserId=sell.uid, dueDate=ahead(2), priority="High"))
        post(admin, "/my-tasks", dict(title="Review January production plan", dueDate=ahead(6), priority="Normal"))
        for u in (admin, md):
            put(u, "/kpi-board", dict(keys=["finance.net-profit", "sales.invoices", "sales.orders", "inventory.stock-value", "production.completed", "procurement.spend", "hr.headcount", "crm.win-rate"]))
        post(md, "/report-builder/saved", dict(name="Sales invoices by customer", dataSource="sales-invoices", columns=["number", "invoiceDate", "customerName", "total"], filters={}, groupBy="customerName", sortBy="invoiceDate", sortDescending=True, isShared=True))
    with step("the books balance"):
        tb = get(admin, f"/reports/trial-balance?from={FIRST_FY}&to={TODAY}")
        assert tb["isBalanced"], "trial balance does not balance"

print(f"\n{'Department':<16}{'steps ok':>9}{'failed':>8}")
for name, r in RESULTS.items():
    print(f"{name:<16}{r['ok']:>9}{len(r['failed']):>8}")
bad = sum(len(r["failed"]) for r in RESULTS.values())
print(f"\nSign in as any of these with the password in DEMO_USER_PASSWORD (default: USER_PASSWORD in this script):")
for email, rs in USERS:
    print(f"  {email:<34} {rs}")
sys.exit(1 if bad else 0)
