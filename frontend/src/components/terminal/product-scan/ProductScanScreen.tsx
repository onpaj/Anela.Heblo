import React, { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { ChevronLeft, ChevronRight, ClipboardList, Loader2 } from 'lucide-react';
import { useScreenView } from '../../../telemetry/useScreenView';
import { useTerminalProductCardQuery, terminalProductKeys } from '../../../api/hooks/useTerminalProduct';
import { useTransportBoxByCodeQuery } from '../../../api/hooks/useTransportBoxes';
import { useSubmitStockTaking } from '../../../api/hooks/useStockTaking';
import { usePermissionsContext } from '../../../auth/PermissionsContext';
import { formatDate } from '../../../utils/formatters';
import TerminalError from '../TerminalError';
import { getTerminalErrorMessage } from '../terminalErrors';
import BoxDetail from '../TransportBoxDetail';
import { ScanShell } from '../shell/ScanShell';
import { SubjectHeader } from '../shell/SubjectHeader';
import { useScanScreen } from '../shell/useScanScreen';
import ProductBoxList from './ProductBoxList';
import StockTakingSheet from './StockTakingSheet';

const STOCK_TAKING_WRITE = 'manufacture.material_inventory.write';

type BoxState = 'Reserve' | 'InTransit' | 'Quarantine';
type View = { kind: 'card' } | { kind: 'boxes'; state: BoxState } | { kind: 'box'; state: BoxState; code: string };

const BOX_STATE_TITLE: Record<BoxState, string> = {
  Reserve: 'Rezerva',
  InTransit: 'V přepravě',
  Quarantine: 'Karanténa',
};

const round2 = (n: number) => Math.round(n * 100) / 100;

const daysAgo = (date: Date | string): number =>
  Math.max(0, Math.floor((Date.now() - new Date(date).getTime()) / 86_400_000));

const daysAgoLabel = (days: number): string =>
  days === 0 ? 'dnes' : days === 1 ? 'před 1 dnem' : `před ${days} dny`;

const Figure: React.FC<{
  label: string; value: number; testId: string; big?: boolean; onClick?: () => void;
}> = ({ label, value, testId, big, onClick }) => {
  const body = (
    <>
      <span className="text-sm text-neutral-gray dark:text-graphite-muted">{label}</span>
      <span className={`${big ? 'text-4xl' : 'text-2xl'} font-bold text-neutral-slate dark:text-graphite-text flex items-center gap-1`}>
        {round2(value)}
        {onClick && <ChevronRight className="h-5 w-5 text-neutral-gray dark:text-graphite-muted" />}
      </span>
    </>
  );
  const cls = 'flex flex-col items-start gap-1 bg-white dark:bg-graphite-surface border border-border-light dark:border-graphite-border rounded-xl p-4 text-left w-full';
  return onClick
    ? <button type="button" data-testid={testId} onClick={onClick} className={`${cls} min-h-[72px]`}>{body}</button>
    : <div data-testid={testId} className={cls}>{body}</div>;
};

const BoxView: React.FC<{ code: string }> = ({ code }) => {
  const { data: box, isFetching, isError, error } = useTransportBoxByCodeQuery(code);
  if (isFetching) return <div className="flex justify-center py-10"><Loader2 className="h-8 w-8 animate-spin text-primary-blue" /></div>;
  if (isError) return <TerminalError message={getTerminalErrorMessage(error)} />;
  if (!box) return <TerminalError message="Box nebyl nalezen" />;
  return <BoxDetail box={box} />;
};

const ProductScanScreen: React.FC = () => {
  useScreenView('Terminal', 'TerminalProductScan');
  const queryClient = useQueryClient();
  const { hasPermission } = usePermissionsContext();
  const canStockTake = hasPermission(STOCK_TAKING_WRITE);

  const [scannedCode, setScannedCode] = useState<string | null>(null);
  const [view, setView] = useState<View>({ kind: 'card' });
  const [sheetOpen, setSheetOpen] = useState(false);
  const submitStockTaking = useSubmitStockTaking();

  const { data: card, isFetching, isError, error, refetch } = useTerminalProductCardQuery(scannedCode);

  const { flash } = useScanScreen({
    onScan: (code) => {
      setView({ kind: 'card' });
      setSheetOpen(false);
      if (code === scannedCode) { void refetch(); return; }
      setScannedCode(code);
    },
  });

  // Exactly one flash per scan resolution.
  React.useEffect(() => {
    if (!scannedCode || isFetching) return;
    if (isError || !card) flash('err', scannedCode);
    else flash('ok', card.productCode ?? scannedCode);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [scannedCode, isFetching, isError, card]);

  const handleStockTaking = async (counted: number) => {
    if (!card) return;
    try {
      await submitStockTaking.mutateAsync({
        productCode: card.productCode ?? scannedCode ?? "",
        targetAmount: counted,
        // Same rule as the desktop modal: soft when the count confirms the current e-shop stock.
        softStockTaking: counted === round2(card.eshopStock ?? 0),
      });
      setSheetOpen(false);
      submitStockTaking.reset();
      await queryClient.invalidateQueries({ queryKey: terminalProductKeys.card(scannedCode) });
    } catch {
      // surfaced through submitStockTaking.error in the sheet
    }
  };

  const showCard = !!card && !isFetching;

  const subject = card
    ? <SubjectHeader code={card.productCode} facts={card.productName} />
    : <SubjectHeader emptyPrompt="Naskenujte štítek produktu" />;

  const actions = view.kind !== 'card' && showCard
    ? [{
        label: 'Zpět',
        variant: 'ghost' as const,
        icon: <ChevronLeft className="h-5 w-5" />,
        testId: 'product-back',
        onClick: () => setView(view.kind === 'box' ? { kind: 'boxes', state: view.state } : { kind: 'card' }),
      }]
    : showCard && canStockTake
      ? [{
          label: 'Inventura',
          icon: <ClipboardList className="h-5 w-5" />,
          testId: 'product-stock-taking',
          onClick: () => { submitStockTaking.reset(); setSheetOpen(true); },
        }]
      : [];

  return (
    <ScanShell subject={subject} actions={actions}>
      {isFetching && (
        <div className="flex justify-center py-10"><Loader2 className="h-8 w-8 animate-spin text-primary-blue" /></div>
      )}
      {isError && error && (
        <TerminalError message={getTerminalErrorMessage(error)} hint="Zkontrolujte kód a naskenujte znovu" />
      )}

      {showCard && view.kind === 'card' && (
        <div className="space-y-3" data-testid="product-card">
          {card.image && (
            <img src={card.image} alt={card.productName} className="mx-auto h-40 object-contain rounded-xl bg-white" />
          )}
          <p className="text-xl font-semibold text-neutral-slate dark:text-graphite-text" data-testid="product-name">{card.productName}</p>
          <Figure big label="Sklad" value={card.warehouseStock ?? 0} testId="product-warehouse-stock" />
          <div className="grid grid-cols-2 gap-3">
            <Figure label="Rezerva" value={card.reserve ?? 0} testId="product-reserve"
              onClick={() => setView({ kind: 'boxes', state: 'Reserve' })} />
            <Figure label="V přepravě" value={card.transport ?? 0} testId="product-transport"
              onClick={() => setView({ kind: 'boxes', state: 'InTransit' })} />
          </div>
          <Figure label="Karanténa" value={card.quarantine ?? 0} testId="product-quarantine"
            onClick={() => setView({ kind: 'boxes', state: 'Quarantine' })} />
          <div data-testid="product-last-stock-taking" className="bg-white dark:bg-graphite-surface border border-border-light dark:border-graphite-border rounded-xl p-4">
            <span className="text-sm text-neutral-gray dark:text-graphite-muted">Poslední inventura</span>
            <p className="text-lg font-semibold text-neutral-slate dark:text-graphite-text">
              {card.lastStockTaking
                ? `${formatDate(card.lastStockTaking)} (${daysAgoLabel(daysAgo(card.lastStockTaking))})`
                : 'Nikdy'}
            </p>
          </div>
        </div>
      )}

      {showCard && view.kind !== 'card' && (
        <div className="space-y-3">
          <h2 className="text-lg font-bold text-neutral-slate dark:text-graphite-text" data-testid="product-drilldown-title">
            {BOX_STATE_TITLE[view.state]} – boxy
          </h2>
          {view.kind === 'boxes' && (
            <ProductBoxList
              productCode={card.productCode ?? ""}
              state={view.state}
              onSelectBox={(code) => setView({ kind: 'box', state: view.state, code })}
            />
          )}
          {view.kind === 'box' && <BoxView code={view.code} />}
        </div>
      )}

      {sheetOpen && card && (
        <StockTakingSheet
          productCode={card.productCode ?? ""}
          productName={card.productName ?? ""}
          currentStock={round2(card.eshopStock ?? 0)}
          isSubmitting={submitStockTaking.isPending}
          error={submitStockTaking.error ? getTerminalErrorMessage(submitStockTaking.error) : null}
          onConfirm={handleStockTaking}
          onCancel={() => setSheetOpen(false)}
        />
      )}
    </ScanShell>
  );
};

export default ProductScanScreen;
