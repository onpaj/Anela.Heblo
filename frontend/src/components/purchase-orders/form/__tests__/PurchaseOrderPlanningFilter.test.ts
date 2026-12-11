import {
  normalizeSupplierName,
  filterPlanningItemsBySupplier,
} from "../PurchaseOrderPlanningFilter";

describe("normalizeSupplierName", () => {
  it("lowercases, trims and collapses whitespace", () => {
    expect(normalizeSupplierName("  ACME   Chemicals  ")).toBe("acme chemicals");
  });

  it("normalises compact s.r.o. suffix", () => {
    expect(normalizeSupplierName("Firma s.r.o.")).toBe("firma sro");
    expect(normalizeSupplierName("Firma sro")).toBe("firma sro");
    expect(normalizeSupplierName("FIRMA S.R.O.")).toBe("firma sro");
  });

  it("normalises a.s. suffix", () => {
    expect(normalizeSupplierName("Velkoobchod a.s.")).toBe("velkoobchod as");
  });

  it("strips commas so 'Firma, s.r.o.' equals 'Firma s.r.o.'", () => {
    expect(normalizeSupplierName("Firma, s.r.o.")).toBe(
      normalizeSupplierName("Firma s.r.o."),
    );
  });

  it("collapses 'spol. s.r.o.' to plain 'sro'", () => {
    // After punctuation removal the input is "firma spol sro", which the
    // final spol rule turns into "firma sro".
    expect(normalizeSupplierName("Firma spol. s.r.o.")).toBe("firma sro");
    expect(normalizeSupplierName("Firma spol. s.r.o.")).toBe(
      normalizeSupplierName("Firma s.r.o."),
    );
  });

  it("pins current behaviour: 'spol. s r.o.' (space after s) is not collapsed", () => {
    expect(normalizeSupplierName("Firma spol. s r.o.")).toBe("firma spol s ro");
  });

  it("pins current behaviour: spaced 's. r. o.' is NOT normalised to 'sro'", () => {
    // Known gap: punctuation is removed before the s.r.o. rule, leaving "s r o".
    expect(normalizeSupplierName("Firma s. r. o.")).toBe("firma s r o");
    expect(normalizeSupplierName("Firma s. r. o.")).not.toBe(
      normalizeSupplierName("Firma s.r.o."),
    );
  });

  it("pins current behaviour: 'as'/'sro' substrings inside words are untouched", () => {
    // After punctuation removal the s.r.o./a.s. rules only ever match the
    // literal "sro"/"as" and rewrite them to themselves, so words that
    // contain these letters are left intact.
    expect(normalizeSupplierName("Basf Sroubky")).toBe("basf sroubky");
  });

  it("keeps Czech diacritics stripped by \\w (non-ASCII letters removed)", () => {
    // [^\w\s] removes non-ASCII letters such as č, ř, á.
    expect(normalizeSupplierName("Čistá příroda s.r.o.")).toBe("ist proda sro");
  });
});

describe("filterPlanningItemsBySupplier", () => {
  const items = [
    { productCode: "A", supplier: "Firma s.r.o." },
    { productCode: "B", supplier: "Firma Plus s.r.o." },
    { productCode: "C", supplier: "Jiný dodavatel a.s." },
    { productCode: "D", supplier: "Firma s. r. o." },
  ];

  it("returns all items when no supplier is selected", () => {
    expect(filterPlanningItemsBySupplier(items, null, false)).toBe(items);
    expect(filterPlanningItemsBySupplier(items, undefined, false)).toBe(items);
  });

  it("returns all items when showAll is true", () => {
    expect(
      filterPlanningItemsBySupplier(items, { name: "Firma s.r.o." }, true),
    ).toBe(items);
  });

  it("matches exactly after normalisation (punctuation/case differences)", () => {
    const result = filterPlanningItemsBySupplier(
      items,
      { name: "JINÝ DODAVATEL, a.s." },
      false,
    );
    expect(result.map((i) => i.productCode)).toEqual(["C"]);
  });

  it("matches by substring in either direction (pins false-positive behaviour)", () => {
    // "firma" is a substring of every Firma* supplier, so all of them match —
    // including "Firma Plus", a different company.
    const result = filterPlanningItemsBySupplier(items, { name: "Firma" }, false);
    expect(result.map((i) => i.productCode)).toEqual(["A", "B", "D"]);
  });

  it("matches when selected name contains the item supplier name", () => {
    const result = filterPlanningItemsBySupplier(
      [{ productCode: "X", supplier: "Firma" }],
      { name: "Firma s.r.o." },
      false,
    );
    expect(result.map((i) => i.productCode)).toEqual(["X"]);
  });

  it("does not match spaced 's. r. o.' variant to compact 's.r.o.' supplier", () => {
    const result = filterPlanningItemsBySupplier(
      items,
      { name: "Firma s.r.o." },
      false,
    );
    // "firma s r o" vs "firma sro" — neither contains the other.
    expect(result.map((i) => i.productCode)).toEqual(["A"]);
  });

  it("returns empty list when nothing matches", () => {
    expect(
      filterPlanningItemsBySupplier(items, { name: "Neznámý" }, false),
    ).toEqual([]);
  });

  it("treats a supplier with no name as empty string (matches everything)", () => {
    // "" is a substring of every normalised supplier name.
    expect(filterPlanningItemsBySupplier(items, {}, false)).toEqual(items);
  });
});
