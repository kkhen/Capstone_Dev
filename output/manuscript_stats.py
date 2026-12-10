import openpyxl
from statistics import mean, pstdev, stdev
from collections import Counter

XLSX = r"C:\Others\Unity\Projects\Capstone (base)\output\Capstone-survey-corrected.xlsx"
CAP = 30

AU_ITEMS = {
    "Functional Suitability": ["FS1", "FS2", "FS3"],
    "Performance Efficiency": ["PE1", "PE2", "PE3"],
    "Compatibility": ["C1", "C2", "C3"],
    "Interaction Capability": ["IC1", "IC2", "IC3"],
    "Reliability": ["R1", "R2", "R3"],
    "Security": ["S1"],
}
IT_GROUPS = [
    ("Functional Suitability", 3), ("Performance Efficiency", 3), ("Compatibility", 3),
    ("Interaction Capability", 3), ("Reliability", 3), ("Security", 2),
    ("Maintainability", 3), ("Flexibility", 3), ("Safety", 3),
]


def band(m):
    if m is None:
        return "N/A"
    if m >= 4.21:
        return "Excellent"
    if m >= 3.41:
        return "Very Good"
    if m >= 2.61:
        return "Good"
    if m >= 1.81:
        return "Fair"
    return "Poor"


def num(v):
    try:
        return float(v)
    except (TypeError, ValueError):
        return None


def load():
    wb = openpyxl.load_workbook(XLSX, data_only=True)

    ws = wb["Actual Users"]
    rows = [r for r in ws.iter_rows(min_row=2, values_only=True) if r[1]]
    au_all = len(rows)
    rows = rows[:CAP]
    hdr = [c.value for c in ws[1]]
    au = []
    for r in rows:
        d = {"type": r[3] or "Not stated", "comment": (r[26] or "").strip()}
        for i, h in enumerate(hdr[4:20], start=4):
            d[h] = num(r[i])
        au.append(d)

    ws = wb["IT Experts"]
    hdr = [c.value for c in ws[1]]
    rows = [r for r in ws.iter_rows(min_row=2, values_only=True) if r[0]]
    it_all = len(rows)
    rows = rows[:CAP]
    it = []
    for r in rows:
        d = {"field": r[3] or "Not stated", "comment": str(r[30] or "").strip(), "vals": [num(x) for x in r[4:30]]}
        it.append(d)

    ws = wb["HARUS"]
    rows = [r for r in ws.iter_rows(min_row=2, values_only=True) if r[0]]
    hs_all = len(rows)
    rows = rows[:CAP]
    hs = []
    for r in rows:
        hs.append({"type": r[3] or "Not stated", "vals": [num(x) for x in r[4:20]], "comment": str(r[20] or "").strip()})
    return au, au_all, it, it_all, hs, hs_all


def stats():
    au, au_all, it, it_all, hs, hs_all = load()
    out = {"au_n": len(au), "au_all": au_all, "it_n": len(it), "it_all": it_all, "hs_n": len(hs), "hs_all": hs_all}

    out["au_types"] = Counter(d["type"] for d in au)
    out["it_fields"] = Counter(d["field"] for d in it)
    out["hs_types"] = Counter(d["type"] for d in hs)

    au_ind = {}
    allv = []
    for k, codes in AU_ITEMS.items():
        vals = [d[c] for d in au for c in codes if d[c] is not None]
        au_ind[k] = {"mean": mean(vals), "n": len(vals), "sd": stdev(vals) if len(vals) > 1 else 0.0}
        allv += vals
    out["au_ind"] = au_ind
    out["au_overall"] = mean(allv)
    out["au_items"] = {c: mean(d[c] for d in au) for codes in AU_ITEMS.values() for c in codes}

    it_ind = {}
    allv = []
    idx = 0
    it_items = []
    for k, n in IT_GROUPS:
        vals = [d["vals"][idx + j] for d in it for j in range(n) if d["vals"][idx + j] is not None]
        it_ind[k] = {"mean": mean(vals), "n": len(vals), "sd": stdev(vals)}
        for j in range(n):
            it_items.append((k, j + 1, mean(d["vals"][idx + j] for d in it)))
        allv += vals
        idx += n
    out["it_ind"] = it_ind
    out["it_overall"] = mean(allv)
    out["it_items"] = it_items

    # HARUS: odd items negative (1,3,5,...), even positive
    manip, comp, tot, adj_m, adj_c = [], [], [], [], []
    for d in hs:
        v = d["vals"]
        conv = []
        adj = []
        for i, x in enumerate(v, start=1):
            if i % 2 == 1:
                conv.append(7 - x)
                adj.append(8 - x)
            else:
                conv.append(x - 1)
                adj.append(x)
        manip.append(sum(conv[:8]) / 48 * 100)
        comp.append(sum(conv[8:]) / 48 * 100)
        tot.append(sum(conv) / 96 * 100)
        adj_m.append(mean(adj[:8]))
        adj_c.append(mean(adj[8:]))
    out["hs"] = {
        "manip": (mean(manip), stdev(manip)), "comp": (mean(comp), stdev(comp)), "total": (mean(tot), stdev(tot)),
        "adj_manip": mean(adj_m), "adj_comp": mean(adj_c), "adj_total": mean(adj_m + adj_c) if False else mean([(a + b) / 2 for a, b in zip(adj_m, adj_c)]),
        "per_resp_total": tot,
    }
    # item-level adjusted means
    items = []
    for i in range(16):
        col = [d["vals"][i] for d in hs]
        items.append(mean(col) if (i + 1) % 2 == 0 else mean(8 - x for x in col))
    out["hs_items_adj"] = items
    out["hs_comments"] = [d["comment"] for d in hs if d["comment"] and d["comment"].lower() not in ("none", "n/a", ".")]
    out["au_comments"] = [d["comment"] for d in au if d["comment"]]
    out["it_comments"] = [d["comment"] for d in it if d["comment"] and d["comment"].lower() not in ("none", "n/a", ".", "nothing to comment", "")]
    return out


if __name__ == "__main__":
    s = stats()
    for k, v in s.items():
        print(k, "=", v)
