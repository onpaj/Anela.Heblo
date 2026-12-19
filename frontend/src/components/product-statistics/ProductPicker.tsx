import React, { useEffect, useRef, useState } from "react";
import { AlertCircle, Search, X } from "lucide-react";
import { useCatalogAutocomplete } from "../../api/hooks/useCatalogAutocomplete";
import { CatalogItemDto } from "../../api/generated/api-client";
import { groupByProductFamily } from "../../utils/productFamily";
import ProductNameSuffix from "../common/ProductNameSuffix";
import {
  MAX_SELECTED_PRODUCTS,
  SelectedProduct,
  toggleFamily,
  toggleProduct,
} from "./productSelection";

/** How many matches the list shows. The endpoint returns no total, so a full page is the only "there may be more" signal. */
export const PRODUCT_PICKER_RESULT_LIMIT = 100;

const SEARCH_MIN_LENGTH = 2;
const SEARCH_DEBOUNCE_MS = 300;

export interface ProductPickerProps {
  selectedProducts: SelectedProduct[];
  onProductsChange: (products: SelectedProduct[]) => void;
  inputId?: string;
}

function toSelectedProduct(item: CatalogItemDto): SelectedProduct {
  const productCode = item.productCode as string;
  return {
    productCode,
    productName: item.productName ?? productCode,
    productNameSuffix: item.productNameSuffix,
  };
}

const checkboxClass =
  "h-4 w-4 rounded border-gray-300 dark:border-graphite-border text-indigo-600 focus:ring-indigo-500";

interface FamilyCheckboxProps {
  label: string;
  checked: boolean;
  indeterminate: boolean;
  onChange: () => void;
}

const FamilyCheckbox: React.FC<FamilyCheckboxProps> = ({
  label,
  checked,
  indeterminate,
  onChange,
}) => {
  const ref = useRef<HTMLInputElement>(null);
  useEffect(() => {
    if (ref.current) {
      ref.current.indeterminate = indeterminate;
    }
  }, [indeterminate]);

  return (
    <label className="flex items-center gap-2 px-2 py-1.5 text-sm font-medium text-gray-900 dark:text-graphite-text cursor-pointer">
      <input
        ref={ref}
        type="checkbox"
        checked={checked}
        onChange={onChange}
        aria-label={`Všechny velikosti: ${label}`}
        className={checkboxClass}
      />
      <span className="truncate">{label}</span>
      <span className="text-xs font-normal text-gray-500 dark:text-graphite-muted">
        všechny velikosti
      </span>
    </label>
  );
};

const ProductPicker: React.FC<ProductPickerProps> = ({
  selectedProducts,
  onProductsChange,
  inputId = "product-statistics-products",
}) => {
  const [searchTerm, setSearchTerm] = useState("");
  const [debouncedTerm, setDebouncedTerm] = useState("");
  const [wasCapExceeded, setWasCapExceeded] = useState(false);

  useEffect(() => {
    const timeoutId = setTimeout(
      () => setDebouncedTerm(searchTerm),
      SEARCH_DEBOUNCE_MS,
    );
    return () => clearTimeout(timeoutId);
  }, [searchTerm]);

  const { data, isLoading, isError } = useCatalogAutocomplete(
    debouncedTerm,
    PRODUCT_PICKER_RESULT_LIMIT,
  );

  const hasSearchTerm = debouncedTerm.length >= SEARCH_MIN_LENGTH;
  const results = (data?.items ?? [])
    .filter((item: CatalogItemDto) => Boolean(item.productCode))
    .map(toSelectedProduct);
  const groups = groupByProductFamily(results);
  const selectedCodes = new Set(selectedProducts.map((p) => p.productCode));
  const isAtCap = selectedProducts.length >= MAX_SELECTED_PRODUCTS;

  const apply = (result: { products: SelectedProduct[]; capExceeded: boolean }) => {
    setWasCapExceeded(result.capExceeded);
    onProductsChange(result.products);
  };

  const renderResults = () => {
    if (!hasSearchTerm) {
      return null;
    }
    if (isError) {
      return (
        <p className="px-2 py-3 text-sm text-red-600 dark:text-red-400">
          Nepodařilo se načíst produkty.
        </p>
      );
    }
    if (isLoading) {
      return (
        <p className="px-2 py-3 text-sm text-gray-500 dark:text-graphite-muted">
          Načítání…
        </p>
      );
    }
    if (groups.length === 0) {
      return (
        <p className="px-2 py-3 text-sm text-gray-500 dark:text-graphite-muted">
          Žádný produkt neodpovídá hledání.
        </p>
      );
    }

    return groups.map((group) => {
      const checkedCount = group.items.filter((item) =>
        selectedCodes.has(item.productCode),
      ).length;
      const allChecked = checkedCount === group.items.length;

      return (
        <div
          key={group.family}
          role="group"
          aria-label={group.items[0].productName}
          className="border-b last:border-b-0 border-gray-100 dark:border-graphite-border py-1"
        >
          <FamilyCheckbox
            label={group.items[0].productName}
            checked={allChecked}
            indeterminate={checkedCount > 0 && !allChecked}
            onChange={() => apply(toggleFamily(selectedProducts, group.items))}
          />
          <div className="pl-6">
            {group.items.map((product) => {
              const isChecked = selectedCodes.has(product.productCode);
              return (
                <label
                  key={product.productCode}
                  className="flex items-center gap-2 px-2 py-1 text-sm text-gray-800 dark:text-graphite-text hover:bg-gray-50 dark:hover:bg-white/5 cursor-pointer"
                >
                  <input
                    type="checkbox"
                    checked={isChecked}
                    onChange={() =>
                      apply(toggleProduct(selectedProducts, product))
                    }
                    aria-label={`${product.productName} (${product.productCode})`}
                    className={checkboxClass}
                  />
                  <span className="min-w-0">
                    <span className="block truncate">
                      {product.productCode}
                    </span>
                    <ProductNameSuffix suffix={product.productNameSuffix} />
                  </span>
                </label>
              );
            })}
          </div>
        </div>
      );
    });
  };

  return (
    <div>
      <label
        htmlFor={inputId}
        className="block text-sm font-medium text-gray-700 dark:text-graphite-text mb-1"
      >
        Produkty
      </label>
      <div className="relative">
        <Search className="absolute left-2 top-1/2 -translate-y-1/2 h-4 w-4 text-gray-400 dark:text-graphite-faint" />
        <input
          id={inputId}
          type="text"
          value={searchTerm}
          onChange={(event) => setSearchTerm(event.target.value)}
          placeholder="Hledat podle názvu nebo kódu…"
          className="w-full pl-8 pr-3 py-1.5 text-sm border border-gray-300 dark:border-graphite-border dark:bg-graphite-surface-2 dark:text-graphite-text rounded-md"
        />
      </div>

      {hasSearchTerm && (
        <div className="mt-1 max-h-48 overflow-y-auto border border-gray-200 dark:border-graphite-border rounded-md bg-white dark:bg-graphite-surface">
          {renderResults()}
          {results.length >= PRODUCT_PICKER_RESULT_LIMIT && (
            <p className="px-2 py-2 text-xs text-gray-500 dark:text-graphite-muted">
              Zobrazeno prvních {PRODUCT_PICKER_RESULT_LIMIT} výsledků, upřesněte
              hledání.
            </p>
          )}
        </div>
      )}

      {selectedProducts.length > 0 && (
        <ul aria-label="Vybrané produkty" className="mt-2 flex flex-wrap gap-1.5 max-h-16 overflow-y-auto">
          {selectedProducts.map((product) => (
            <li
              key={product.productCode}
              className="inline-flex items-center gap-1 pl-2 pr-1 py-0.5 text-xs whitespace-nowrap rounded-full bg-indigo-50 text-indigo-700 dark:bg-graphite-surface-2 dark:text-graphite-accent"
            >
              <span>
                {product.productName} ({product.productCode})
              </span>
              <button
                type="button"
                aria-label={`Odebrat ${product.productName} (${product.productCode})`}
                onClick={() =>
                  apply(toggleProduct(selectedProducts, product))
                }
                className="p-0.5 rounded-full hover:bg-indigo-100 dark:hover:bg-white/10"
              >
                <X className="h-3 w-3" />
              </button>
            </li>
          ))}
        </ul>
      )}

      {wasCapExceeded ? (
        <div className="mt-1 flex items-center text-sm text-red-600 dark:text-red-400">
          <AlertCircle className="h-4 w-4 mr-1" />
          Porovnat lze nejvýše {MAX_SELECTED_PRODUCTS} produktů, další výběr byl
          ignorován.
        </div>
      ) : (
        isAtCap && (
          <div className="mt-1 text-sm text-gray-500 dark:text-graphite-muted">
            Maximálně {MAX_SELECTED_PRODUCTS} produktů.
          </div>
        )
      )}
    </div>
  );
};

export default ProductPicker;
