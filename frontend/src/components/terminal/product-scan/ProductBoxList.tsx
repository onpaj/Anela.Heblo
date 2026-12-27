import React from 'react';
import { Loader2 } from 'lucide-react';
import { useTransportBoxesQuery } from '../../../api/hooks/useTransportBoxes';
import TransportBoxStateBadge from '../../transport/box-detail/components/TransportBoxStateBadge';
import TerminalError from '../TerminalError';
import { getTerminalErrorMessage } from '../terminalErrors';

interface ProductBoxListProps {
  productCode: string;
  /** TransportBoxState name: 'Reserve' | 'InTransit' | 'Quarantine' */
  state: string;
  onSelectBox: (boxCode: string) => void;
}

// The backend filter is a substring match; if more boxes match than fit one page, show a notice.
const PAGE_SIZE = 100;

const ProductBoxList: React.FC<ProductBoxListProps> = ({ productCode, state, onSelectBox }) => {
  const { data, isFetching, isError, error } = useTransportBoxesQuery({
    state, productCode, take: PAGE_SIZE, sortBy: 'code',
  });

  if (isFetching) {
    return <div className="flex justify-center py-10"><Loader2 className="h-8 w-8 animate-spin text-primary-blue" /></div>;
  }
  if (isError) return <TerminalError message={getTerminalErrorMessage(error)} />;

  // The backend filter is a substring match, so keep only boxes that hold exactly this product.
  const rows = (data?.items ?? [])
    .map((box) => ({
      box,
      amount: (box.items ?? [])
        .filter((i) => i.productCode?.toUpperCase() === productCode.toUpperCase())
        .reduce((sum, i) => sum + (i.amount ?? 0), 0),
      matches: (box.items ?? []).some((i) => i.productCode?.toUpperCase() === productCode.toUpperCase()),
    }))
    .filter((r) => r.matches);

  const truncated = (data?.totalCount ?? 0) > (data?.items?.length ?? 0);

  if (rows.length === 0 && !truncated) {
    return <p data-testid="product-box-empty" className="text-center py-6 text-neutral-gray dark:text-graphite-muted">Žádné boxy s tímto produktem</p>;
  }

  return (
    <div className="space-y-3" data-testid="product-box-list">
      {truncated && (
        <p data-testid="product-box-truncated" className="text-sm text-center text-amber-700 dark:text-amber-400">
          Zobrazeno prvních {data?.items?.length} boxů z {data?.totalCount}; seznam může být neúplný.
        </p>
      )}
      {rows.map(({ box, amount }) => (
        <button
          key={box.id}
          type="button"
          data-testid={`product-box-${box.code}`}
          onClick={() => box.code && onSelectBox(box.code)}
          className="w-full min-h-[64px] flex items-center justify-between gap-3 text-left bg-white dark:bg-graphite-surface border border-border-light dark:border-graphite-border rounded-xl p-4"
        >
          <div className="min-w-0">
            <div className="font-mono text-lg font-semibold text-neutral-slate dark:text-graphite-text">{box.code}</div>
            <div className="text-sm text-neutral-gray dark:text-graphite-muted truncate">{box.location || 'Bez umístění'}</div>
          </div>
          <div className="flex flex-col items-end gap-1">
            <span className="text-xl font-bold text-neutral-slate dark:text-graphite-text">{amount} ks</span>
            <TransportBoxStateBadge state={box.state ?? ""} size="sm" />
          </div>
        </button>
      ))}
    </div>
  );
};

export default ProductBoxList;
