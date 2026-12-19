import {
  MAX_SELECTED_PRODUCTS,
  toggleFamily,
  toggleProduct,
} from "../productSelection";

const make = (prefix: string, count: number) =>
  Array.from({ length: count }, (_, i) => ({
    productCode: `${prefix}${String(i).padStart(3, "0")}`,
    productName: prefix,
  }));

describe("productSelection", () => {
  test("toggleProduct adds and removes", () => {
    const [a] = make("AAAAAA", 1);
    const added = toggleProduct([], a);
    expect(added.products).toEqual([a]);
    expect(toggleProduct(added.products, a).products).toEqual([]);
  });

  test("an 11th product cannot be selected and flags the limit", () => {
    const ten = make("AAAAAA", MAX_SELECTED_PRODUCTS);
    const eleventh = make("BBBBBB", 1)[0];

    const result = toggleProduct(ten, eleventh);

    expect(result.products).toEqual(ten);
    expect(result.capExceeded).toBe(true);
  });

  test("toggleFamily adds every missing size", () => {
    const family = make("AAAAAA", 3);
    const result = toggleFamily([family[0]], family);

    expect(result.products.map((p) => p.productCode)).toEqual(
      family.map((p) => p.productCode),
    );
    expect(result.capExceeded).toBe(false);
  });

  test("toggleFamily stops at the limit and flags it", () => {
    const other = make("BBBBBB", 8);
    const family = make("AAAAAA", 4);

    const result = toggleFamily(other, family);

    expect(result.products).toHaveLength(MAX_SELECTED_PRODUCTS);
    expect(result.products.slice(8)).toEqual(family.slice(0, 2));
    expect(result.capExceeded).toBe(true);
  });

  test("a family of more than 10 sizes selects the first 10", () => {
    const family = make("AAAAAA", 12);

    const result = toggleFamily([], family);

    expect(result.products).toEqual(family.slice(0, 10));
    expect(result.capExceeded).toBe(true);
  });

  test("toggleFamily on a fully selected family clears it and keeps others", () => {
    const family = make("AAAAAA", 2);
    const other = make("BBBBBB", 1);

    const result = toggleFamily([...other, ...family], family);

    expect(result.products).toEqual(other);
  });
});
