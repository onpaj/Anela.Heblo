// Helpers for matching purchase planning list items to the selected supplier.
// Extracted verbatim from PurchaseOrderForm so they can be unit-tested.

// Helper function to normalize supplier names for comparison
export const normalizeSupplierName = (name: string): string => {
  return name
    .toLowerCase()
    .trim()
    .replace(/\s+/g, ' ')  // normalize whitespace
    .replace(/[^\w\s]/g, '') // remove special characters
    .replace(/s\.?r\.?o\.?/g, 'sro') // normalize s.r.o variations
    .replace(/a\.?s\.?/g, 'as') // normalize a.s variations
    .replace(/spol\.?\s*s\.?r\.?o\.?/g, 'sro'); // normalize spol s.r.o variations
};

// Filter planning items based on selected supplier
export const filterPlanningItemsBySupplier = <T extends { supplier: string }>(
  items: T[],
  selectedSupplier: { name?: string } | null | undefined,
  showAll: boolean,
): T[] => {
  // If no supplier is selected, always show all items regardless of toggle state
  if (!selectedSupplier) {
    return items;
  }

  // If toggle is set to show all, show all items
  if (showAll) {
    return items;
  }

  const selectedSupplierNormalized = normalizeSupplierName(selectedSupplier.name || '');

  // Filter by selected supplier using flexible name matching
  return items.filter(item => {
    const itemSupplierNormalized = normalizeSupplierName(item.supplier);

    // Try exact match first
    if (itemSupplierNormalized === selectedSupplierNormalized) {
      return true;
    }

    // Try partial match (contains)
    if (itemSupplierNormalized.includes(selectedSupplierNormalized) ||
        selectedSupplierNormalized.includes(itemSupplierNormalized)) {
      return true;
    }

    return false;
  });
};
