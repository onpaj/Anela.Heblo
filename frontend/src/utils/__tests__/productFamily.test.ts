import { getProductFamily, groupByProductFamily } from "../productFamily";

describe("productFamily", () => {
  test("family is the first 6 characters of the code", () => {
    expect(getProductFamily("ABC123001")).toBe("ABC123");
    expect(getProductFamily("AB12")).toBe("AB12");
  });

  test("groups by family keeping first-seen order", () => {
    const groups = groupByProductFamily([
      { productCode: "ABC123001" },
      { productCode: "XYZ999001" },
      { productCode: "ABC123002" },
    ]);

    expect(groups.map((g) => g.family)).toEqual(["ABC123", "XYZ999"]);
    expect(groups[0].items.map((i) => i.productCode)).toEqual([
      "ABC123001",
      "ABC123002",
    ]);
  });

  test("a single-size product is a family of one", () => {
    expect(groupByProductFamily([{ productCode: "SOLO01" }])).toEqual([
      { family: "SOLO01", items: [{ productCode: "SOLO01" }] },
    ]);
  });
});
