/**
 * Product family = the first 6 characters of the product code. Mirrors
 * `CatalogAggregate.ProductFamily` in the backend; keep both in sync.
 */
export const PRODUCT_FAMILY_CODE_LENGTH = 6;

export function getProductFamily(productCode: string): string {
  return productCode.slice(0, PRODUCT_FAMILY_CODE_LENGTH);
}

export interface ProductFamilyGroup<T extends { productCode: string }> {
  family: string;
  items: T[];
}

/** Groups items by family, keeping first-seen order of both families and items. */
export function groupByProductFamily<T extends { productCode: string }>(
  items: T[],
): ProductFamilyGroup<T>[] {
  const groups = new Map<string, ProductFamilyGroup<T>>();
  for (const item of items) {
    const family = getProductFamily(item.productCode);
    const group = groups.get(family);
    if (group) {
      group.items.push(item);
    } else {
      groups.set(family, { family, items: [item] });
    }
  }
  return Array.from(groups.values());
}
