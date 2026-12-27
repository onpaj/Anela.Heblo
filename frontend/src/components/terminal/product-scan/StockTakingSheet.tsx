import React, { useState } from 'react';
import { AlertCircle } from 'lucide-react';
import { BottomSheet } from '../shell/BottomSheet';

interface StockTakingSheetProps {
  productCode: string;
  productName: string;
  currentStock: number;
  isSubmitting: boolean;
  error?: string | null;
  onConfirm: (counted: number) => void;
  onCancel: () => void;
}

const StockTakingSheet: React.FC<StockTakingSheetProps> = ({
  productCode, productName, currentStock, isSubmitting, error, onConfirm, onCancel,
}) => {
  const [value, setValue] = useState(String(currentStock));
  const [validation, setValidation] = useState<string | null>(null);

  const submit = () => {
    const parsed = parseFloat(value);
    if (value.trim() === '' || isNaN(parsed) || parsed < 0) {
      setValidation('Zadejte počet kusů (0 nebo více)');
      return;
    }
    onConfirm(parsed);
  };

  return (
    <BottomSheet open onClose={onCancel} hasInput ariaLabel={`Inventura – ${productName}`} testId="stock-taking-sheet">
      <div className="space-y-4">
        <div>
          <p className="font-semibold text-neutral-slate dark:text-graphite-text">{productName}</p>
          <p className="text-xs text-neutral-gray dark:text-graphite-muted font-mono">
            {productCode} • Evidováno: {currentStock}
          </p>
        </div>
        <input
          type="number"
          inputMode="decimal"
          autoFocus
          value={value}
          onChange={(e) => { setValue(e.target.value); setValidation(null); }}
          onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); submit(); } }}
          step="1"
          min="0"
          placeholder="Napočítané množství"
          data-testid="stock-taking-input"
          className="w-full px-4 py-3 text-2xl text-center border border-border-light dark:border-graphite-border dark:bg-graphite-surface-2 dark:text-graphite-text rounded-xl focus:outline-none focus:ring-2 focus:ring-primary-blue"
        />
        {(validation || error) && (
          <div role="alert" className="flex items-center gap-1 text-sm text-red-600 dark:text-red-400">
            <AlertCircle className="h-4 w-4" /> {validation ?? error}
          </div>
        )}
        <div className="flex gap-3">
          <button
            type="button"
            onClick={onCancel}
            disabled={isSubmitting}
            className="flex-1 py-4 text-base font-medium text-neutral-slate dark:text-graphite-text bg-gray-100 dark:bg-graphite-surface-2 rounded-xl disabled:opacity-50"
          >
            Zrušit
          </button>
          <button
            type="button"
            onClick={submit}
            disabled={isSubmitting}
            data-testid="stock-taking-confirm"
            className="flex-1 py-4 text-base font-semibold text-white bg-primary-blue rounded-xl disabled:opacity-50"
          >
            {isSubmitting ? 'Ukládám…' : 'Potvrdit'}
          </button>
        </div>
      </div>
    </BottomSheet>
  );
};

export default StockTakingSheet;
