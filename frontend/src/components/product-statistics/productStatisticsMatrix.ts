export interface MatrixSeries {
  productCode: string;
  productName: string;
  values: number[];
}

export interface MatrixRow {
  productCode: string;
  productName: string;
  values: number[];
  total: number;
  /** Share of the grand total in percent; null when the grand total is 0. */
  share: number | null;
}

export interface Matrix {
  rows: MatrixRow[];
  monthTotals: number[];
  grandTotal: number;
}

export function buildMatrix(months: string[], series: MatrixSeries[]): Matrix {
  const rows = series.map((item) => {
    const values = months.map((_, index) => item.values[index] ?? 0);
    return {
      productCode: item.productCode,
      productName: item.productName,
      values,
      total: values.reduce((sum, value) => sum + value, 0),
    };
  });

  const grandTotal = rows.reduce((sum, row) => sum + row.total, 0);
  const monthTotals = months.map((_, index) =>
    rows.reduce((sum, row) => sum + row.values[index], 0),
  );

  return {
    rows: rows.map((row) => ({
      ...row,
      share: grandTotal === 0 ? null : (row.total / grandTotal) * 100,
    })),
    monthTotals,
    grandTotal,
  };
}
