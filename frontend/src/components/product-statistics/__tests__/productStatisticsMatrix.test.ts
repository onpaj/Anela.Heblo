import { buildMatrix } from "../productStatisticsMatrix";

const months = ["2025-01", "2025-02"];

describe("buildMatrix", () => {
  test("computes row totals, month totals and grand total", () => {
    const matrix = buildMatrix(months, [
      { productCode: "A", productName: "A", values: [10, 20] },
      { productCode: "B", productName: "B", values: [5, 15] },
    ]);

    expect(matrix.rows.map((r) => r.total)).toEqual([30, 20]);
    expect(matrix.monthTotals).toEqual([15, 35]);
    expect(matrix.grandTotal).toBe(50);
  });

  test("shares add up to 100", () => {
    const matrix = buildMatrix(months, [
      { productCode: "A", productName: "A", values: [10, 20] },
      { productCode: "B", productName: "B", values: [5, 15] },
    ]);

    expect(matrix.rows.map((r) => r.share)).toEqual([60, 40]);
  });

  test("share is null when every total is zero", () => {
    const matrix = buildMatrix(months, [
      { productCode: "A", productName: "A", values: [0, 0] },
    ]);

    expect(matrix.rows[0].share).toBeNull();
    expect(matrix.grandTotal).toBe(0);
  });

  test("a product with no data keeps a zero row and 0 share", () => {
    const matrix = buildMatrix(months, [
      { productCode: "A", productName: "A", values: [4, 6] },
      { productCode: "B", productName: "B", values: [] },
    ]);

    expect(matrix.rows[1].values).toEqual([0, 0]);
    expect(matrix.rows[1].share).toBe(0);
  });
});
