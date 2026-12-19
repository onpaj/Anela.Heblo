import React from "react";
import { render, screen, fireEvent, within, act } from "@testing-library/react";
import ProductPicker, { PRODUCT_PICKER_RESULT_LIMIT } from "../ProductPicker";

let mockItems: any[] = [];
const baseItems = [
  { productCode: "KREM01001", productName: "Krém", productNameSuffix: "30 ml" },
  { productCode: "KREM01002", productName: "Krém", productNameSuffix: "50 ml" },
  { productCode: "MYDL02001", productName: "Mýdlo", productNameSuffix: "100 g" },
];

let mockIsError = false;
let mockIsLoading = false;

mockItems = baseItems;

jest.mock("../../../api/hooks/useCatalogAutocomplete", () => ({
  useCatalogAutocomplete: () => ({
    data: { items: mockItems },
    isLoading: mockIsLoading,
    isError: mockIsError,
  }),
}));

jest.useFakeTimers();

const search = () => {
  fireEvent.change(screen.getByLabelText("Produkty"), {
    target: { value: "kr" },
  });
  act(() => {
    jest.advanceTimersByTime(400);
  });
};

describe("ProductPicker", () => {
  beforeEach(() => {
    mockItems = baseItems;
    mockIsError = false;
    mockIsLoading = false;
  });

  test("shows a failure message when the search errors", () => {
    mockIsError = true;
    mockItems = [];
    render(<ProductPicker selectedProducts={[]} onProductsChange={jest.fn()} />);
    search();

    expect(screen.getByText("Nepodařilo se načíst produkty.")).toBeInTheDocument();
  });

  test("shows a truncation notice when the result limit is reached", () => {
    mockItems = Array.from({ length: PRODUCT_PICKER_RESULT_LIMIT }, (_, i) => ({
      productCode: `P${String(i).padStart(5, "0")}`,
      productName: `Produkt ${i}`,
    }));
    render(<ProductPicker selectedProducts={[]} onProductsChange={jest.fn()} />);
    search();

    expect(screen.getByText(/Zobrazeno prvních/)).toBeInTheDocument();
  });

  test("groups results by product family with a family checkbox", () => {
    render(<ProductPicker selectedProducts={[]} onProductsChange={jest.fn()} />);
    search();

    const groups = screen.getAllByRole("group");
    expect(groups).toHaveLength(2);
    expect(within(groups[0]).getAllByRole("checkbox")).toHaveLength(3);
    expect(within(groups[1]).getAllByRole("checkbox")).toHaveLength(2);
    expect(
      screen.getByRole("checkbox", { name: "Všechny velikosti: Krém" }),
    ).toBeInTheDocument();
  });

  test("checking the family adds all its sizes", () => {
    const onChange = jest.fn();
    render(<ProductPicker selectedProducts={[]} onProductsChange={onChange} />);
    search();

    fireEvent.click(
      screen.getByRole("checkbox", { name: "Všechny velikosti: Krém" }),
    );

    expect(onChange.mock.calls[0][0].map((p: any) => p.productCode)).toEqual([
      "KREM01001",
      "KREM01002",
    ]);
  });

  test("a single size can be toggled on its own", () => {
    const onChange = jest.fn();
    render(<ProductPicker selectedProducts={[]} onProductsChange={onChange} />);
    search();

    fireEvent.click(screen.getByRole("checkbox", { name: "Krém (KREM01002)" }));

    expect(onChange.mock.calls[0][0].map((p: any) => p.productCode)).toEqual([
      "KREM01002",
    ]);
  });

  test("selected products show as removable chips", () => {
    const onChange = jest.fn();
    render(
      <ProductPicker
        selectedProducts={[{ productCode: "KREM01001", productName: "Krém" }]}
        onProductsChange={onChange}
      />,
    );

    fireEvent.click(screen.getByRole("button", { name: "Odebrat Krém (KREM01001)" }));

    expect(onChange).toHaveBeenCalledWith([]);
  });

  test("selecting past the limit is refused with the limit message", () => {
    const ten = Array.from({ length: 10 }, (_, i) => ({
      productCode: `ZZZ${String(i).padStart(3, "0")}1`,
      productName: `P${i}`,
    }));
    const onChange = jest.fn();
    render(<ProductPicker selectedProducts={ten} onProductsChange={onChange} />);
    search();

    fireEvent.click(screen.getByRole("checkbox", { name: "Mýdlo (MYDL02001)" }));

    expect(onChange).toHaveBeenCalledWith(ten);
    expect(
      screen.getByText(/Porovnat lze nejvýše 10 produktů/),
    ).toBeInTheDocument();
  });

  test("ignores catalog rows without a product code", () => {
    mockItems = [
      { productCode: "", productName: "Bez kódu" },
      { productCode: "KREM01001", productName: "Krém", productNameSuffix: "30 ml" },
    ];
    render(<ProductPicker selectedProducts={[]} onProductsChange={jest.fn()} />);
    search();

    expect(screen.queryByText("Bez kódu")).not.toBeInTheDocument();
    expect(screen.getAllByRole("group")).toHaveLength(1);
  });

  test("family checkbox is indeterminate and unchecked when only some sizes are selected", () => {
    render(
      <ProductPicker
        selectedProducts={[{ productCode: "KREM01001", productName: "Krém" }]}
        onProductsChange={jest.fn()}
      />,
    );
    search();

    const family = screen.getByRole("checkbox", {
      name: "Všechny velikosti: Krém",
    }) as HTMLInputElement;
    expect(family.checked).toBe(false);
    expect(family.indeterminate).toBe(true);
  });

  test("family checkbox is checked and not indeterminate when all sizes are selected", () => {
    render(
      <ProductPicker
        selectedProducts={[
          { productCode: "KREM01001", productName: "Krém" },
          { productCode: "KREM01002", productName: "Krém" },
        ]}
        onProductsChange={jest.fn()}
      />,
    );
    search();

    const family = screen.getByRole("checkbox", {
      name: "Všechny velikosti: Krém",
    }) as HTMLInputElement;
    expect(family.checked).toBe(true);
    expect(family.indeterminate).toBe(false);
  });

  test("clicking a fully selected family removes its sizes and keeps others", () => {
    const onChange = jest.fn();
    const other = { productCode: "MYDL02001", productName: "Mýdlo" };
    render(
      <ProductPicker
        selectedProducts={[
          { productCode: "KREM01001", productName: "Krém" },
          { productCode: "KREM01002", productName: "Krém" },
          other,
        ]}
        onProductsChange={onChange}
      />,
    );
    search();

    fireEvent.click(
      screen.getByRole("checkbox", { name: "Všechny velikosti: Krém" }),
    );

    expect(onChange).toHaveBeenCalledWith([other]);
  });
});
