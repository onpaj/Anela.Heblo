import React from "react";
import { ProductStatisticsSeries } from "./ProductStatisticsChart";
import { buildMatrix } from "./productStatisticsMatrix";

export interface ProductStatisticsTableProps {
  months: string[];
  series: ProductStatisticsSeries[];
}

const numberFormatter = new Intl.NumberFormat("cs-CZ", {
  maximumFractionDigits: 2,
});
const shareFormatter = new Intl.NumberFormat("cs-CZ", {
  minimumFractionDigits: 1,
  maximumFractionDigits: 1,
});

// Alignment is appended per column rather than baked in: Tailwind emits text-left
// before text-right, so a class string holding both would always render right.
const cellClass =
  "px-4 py-2 text-sm text-gray-900 dark:text-graphite-text whitespace-nowrap";
const headerClass =
  "px-4 py-2 text-xs font-medium uppercase tracking-wider text-gray-500 dark:text-graphite-muted whitespace-nowrap";
const stickyClass =
  "sticky left-0 z-10 border-r border-gray-200 dark:border-graphite-border";

const ProductStatisticsTable: React.FC<ProductStatisticsTableProps> = ({
  months,
  series,
}) => {
  if (months.length === 0 || series.length === 0) {
    return (
      <div className="py-8 text-center text-sm text-gray-500 dark:text-graphite-muted">
        Žádná data k zobrazení
      </div>
    );
  }

  const { rows, monthTotals, grandTotal } = buildMatrix(months, series);

  return (
    <div className="w-full overflow-x-auto border border-gray-200 dark:border-graphite-border rounded-lg">
      <table className="min-w-full divide-y divide-gray-200 dark:divide-graphite-border">
        <thead className="bg-gray-50 dark:bg-graphite-surface-2">
          <tr>
            <th
              scope="col"
              className={`${headerClass} text-left ${stickyClass} bg-gray-50 dark:bg-graphite-surface-2`}
            >
              Produkt
            </th>
            {months.map((month) => (
              <th
                key={month}
                scope="col"
                className={`${headerClass} text-right font-mono`}
              >
                {month}
              </th>
            ))}
            <th scope="col" className={`${headerClass} text-right`}>
              Celkem
            </th>
            <th scope="col" className={`${headerClass} text-right`}>
              Podíl %
            </th>
          </tr>
        </thead>

        <tbody className="bg-white dark:bg-graphite-surface divide-y divide-gray-200 dark:divide-graphite-border">
          {rows.map((row) => (
            <tr key={row.productCode}>
              <th
                scope="row"
                title={`${row.productName} (${row.productCode})`}
                className={`${cellClass} text-left font-normal ${stickyClass} bg-white dark:bg-graphite-surface`}
              >
                {row.productName} ({row.productCode})
              </th>
              {row.values.map((value, index) => (
                <td key={months[index]} className={`${cellClass} text-right`}>
                  {numberFormatter.format(value)}
                </td>
              ))}
              <td className={`${cellClass} text-right font-semibold`}>
                {numberFormatter.format(row.total)}
              </td>
              <td className={`${cellClass} text-right`}>
                {row.share === null ? "—" : shareFormatter.format(row.share)}
              </td>
            </tr>
          ))}
        </tbody>

        <tfoot className="bg-gray-50 dark:bg-graphite-surface-2">
          <tr>
            <th
              scope="row"
              className={`${cellClass} text-left font-semibold ${stickyClass} bg-gray-50 dark:bg-graphite-surface-2`}
            >
              Celkem
            </th>
            {monthTotals.map((value, index) => (
              <td
                key={months[index]}
                className={`${cellClass} text-right font-semibold`}
              >
                {numberFormatter.format(value)}
              </td>
            ))}
            <td className={`${cellClass} text-right font-semibold`}>
              {numberFormatter.format(grandTotal)}
            </td>
            <td className={`${cellClass} text-right font-semibold`}>
              {grandTotal === 0 ? "—" : shareFormatter.format(100)}
            </td>
          </tr>
        </tfoot>
      </table>
    </div>
  );
};

export default ProductStatisticsTable;
