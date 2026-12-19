export interface SelectedProduct {
  productCode: string;
  productName: string;
  productNameSuffix?: string;
}

export const MAX_SELECTED_PRODUCTS = 10;

export interface SelectionResult {
  products: SelectedProduct[];
  /** True when the cap dropped at least one requested product. */
  capExceeded: boolean;
}

/** Toggles one product. Adding past the cap is refused. */
export function toggleProduct(
  selected: SelectedProduct[],
  product: SelectedProduct,
  max: number = MAX_SELECTED_PRODUCTS,
): SelectionResult {
  if (selected.some((item) => item.productCode === product.productCode)) {
    return {
      products: selected.filter(
        (item) => item.productCode !== product.productCode,
      ),
      capExceeded: false,
    };
  }

  if (selected.length >= max) {
    return { products: selected, capExceeded: true };
  }

  return { products: [...selected, product], capExceeded: false };
}

/**
 * Checks or clears a whole family. Checking adds the missing sizes in catalog order
 * until the cap is reached; unchecking removes every size of the family.
 */
export function toggleFamily(
  selected: SelectedProduct[],
  familyItems: SelectedProduct[],
  max: number = MAX_SELECTED_PRODUCTS,
): SelectionResult {
  const familyCodes = new Set(familyItems.map((item) => item.productCode));
  const selectedCodes = new Set(selected.map((item) => item.productCode));
  const allChecked = familyItems.every((item) =>
    selectedCodes.has(item.productCode),
  );

  if (allChecked) {
    return {
      products: selected.filter((item) => !familyCodes.has(item.productCode)),
      capExceeded: false,
    };
  }

  const missing = familyItems.filter(
    (item) => !selectedCodes.has(item.productCode),
  );
  const room = Math.max(0, max - selected.length);
  return {
    products: [...selected, ...missing.slice(0, room)],
    capExceeded: missing.length > room,
  };
}
