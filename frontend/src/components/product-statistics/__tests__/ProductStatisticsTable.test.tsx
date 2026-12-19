import React from "react";
import { render, screen, within } from "@testing-library/react";
import ProductStatisticsTable from "../ProductStatisticsTable";

const months = ["2025-01", "2025-02", "2025-03"];
const series = [
  { productCode: "PROD-A", productName: "Krém", values: [120, 98, 142] },
  { productCode: "PROD-B", productName: "Mýdlo", values: [40, 52, 48] },
];

describe("ProductStatisticsTable", () => {
  test("renders one matrix with all products and no tabs", () => {
    render(<ProductStatisticsTable months={months} series={series} />);

    expect(screen.getAllByRole("table")).toHaveLength(1);
    expect(screen.queryAllByRole("tab")).toHaveLength(0);
    expect(
      screen.getAllByRole("columnheader").map((h) => h.textContent),
    ).toEqual(["Produkt", ...months, "Celkem", "Podíl %"]);
    expect(screen.getByText("Krém (PROD-A)")).toBeInTheDocument();
    expect(screen.getByText("Mýdlo (PROD-B)")).toBeInTheDocument();
  });

  test("months run oldest to newest from left to right", () => {
    render(<ProductStatisticsTable months={months} series={series} />);

    const headers = screen
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headers.indexOf("2025-01")).toBeLessThan(headers.indexOf("2025-03"));
  });

  test("shows row total and share with one decimal", () => {
    render(<ProductStatisticsTable months={months} series={series} />);

    // Krém: 360 of 500 = 72,0 %; Mýdlo: 140 of 500 = 28,0 %
    const krem = screen.getByRole("row", { name: /Krém/ });
    const cells = within(krem).getAllByRole("cell");
    expect(cells[3]).toHaveTextContent("360");
    expect(cells[4]).toHaveTextContent("72,0");

    const mydlo = screen.getByRole("row", { name: /Mýdlo/ });
    expect(within(mydlo).getAllByRole("cell")[4]).toHaveTextContent("28,0");
  });

  test("footer sums each month and the grand total", () => {
    render(<ProductStatisticsTable months={months} series={series} />);

    const footer = screen.getAllByRole("row").pop() as HTMLElement;
    expect(
      within(footer)
        .getAllByRole("cell")
        .map((c) => c.textContent),
    ).toEqual(["160", "150", "190", "500", "100,0"]);
  });

  test("shows an em dash for share when all totals are zero", () => {
    render(
      <ProductStatisticsTable
        months={months}
        series={[{ productCode: "PROD-A", productName: "Krém", values: [0, 0, 0] }]}
      />,
    );

    const row = screen.getByRole("row", { name: /Krém/ });
    expect(within(row).getAllByRole("cell").pop()).toHaveTextContent("—");

    const footer = screen.getAllByRole("row").pop() as HTMLElement;
    expect(within(footer).getAllByRole("cell").pop()).toHaveTextContent("—");
  });

  test("first column is sticky", () => {
    render(<ProductStatisticsTable months={months} series={series} />);

    expect(screen.getByText("Krém (PROD-A)").className).toContain("sticky");
    expect(screen.getByRole("columnheader", { name: "Produkt" }).className).toContain(
      "sticky",
    );
  });

  test("shows the empty state without data", () => {
    render(<ProductStatisticsTable months={[]} series={[]} />);

    expect(screen.getByText("Žádná data k zobrazení")).toBeInTheDocument();
  });
});
