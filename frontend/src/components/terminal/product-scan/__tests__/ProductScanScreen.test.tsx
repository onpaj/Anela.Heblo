import React from 'react';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import ProductScanScreen from '../ProductScanScreen';
import { ScanProvider } from '../../shell/ScanProvider';
import { useTerminalProductCardQuery } from '../../../../api/hooks/useTerminalProduct';
import { useTransportBoxesQuery, useTransportBoxByCodeQuery } from '../../../../api/hooks/useTransportBoxes';
import { useSubmitStockTaking } from '../../../../api/hooks/useStockTaking';
import { usePermissionsContext } from '../../../../auth/PermissionsContext';

jest.mock('../../../../api/hooks/useTerminalProduct', () => ({
  useTerminalProductCardQuery: jest.fn(),
  terminalProductKeys: { card: (c: string | null) => ['card', c] },
}));
jest.mock('../../../../api/hooks/useTransportBoxes', () => ({
  useTransportBoxesQuery: jest.fn(),
  useTransportBoxByCodeQuery: jest.fn(),
}));
jest.mock('../../../../api/hooks/useStockTaking', () => ({ useSubmitStockTaking: jest.fn() }));
jest.mock('../../../../auth/PermissionsContext', () => ({ usePermissionsContext: jest.fn() }));
jest.mock('@tanstack/react-query', () => ({
  ...jest.requireActual('@tanstack/react-query'),
  useQueryClient: () => ({ invalidateQueries: mockInvalidate }),
}));

const mockInvalidate = jest.fn().mockResolvedValue(undefined);
const mockCard = useTerminalProductCardQuery as jest.Mock;
const mockBoxes = useTransportBoxesQuery as jest.Mock;
const mockBoxByCode = useTransportBoxByCodeQuery as jest.Mock;
const mockSubmit = useSubmitStockTaking as jest.Mock;
const mockPerms = usePermissionsContext as jest.Mock;

const card = {
  productCode: 'KRE005015',
  productName: 'Krém 15 ml',
  image: null,
  warehouseStock: 12,
  eshopStock: 10,
  reserve: 7,
  transport: 3,
  quarantine: 0,
  lastStockTaking: new Date(Date.now() - 3 * 86_400_000),
};

const mutateAsync = jest.fn();

beforeEach(() => {
  jest.useFakeTimers();
  jest.clearAllMocks();
  mockCard.mockReturnValue({ data: card, isFetching: false, isError: false, refetch: jest.fn() });
  mockBoxes.mockReturnValue({
    data: {
      items: [
        { id: 1, code: 'B001', state: 'Reserve', location: 'Kumbal', items: [{ productCode: 'KRE005015', amount: 5 }, { productCode: 'KRE005015', amount: 2 }] },
        { id: 2, code: 'B002', state: 'Reserve', items: [{ productCode: 'KRE0050150', amount: 9 }] },
      ],
    },
    isFetching: false,
    isError: false,
  });
  mockBoxByCode.mockReturnValue({ data: { id: 1, code: 'B001', state: 'Reserve', items: [], stateLog: [] }, isFetching: false, isError: false });
  mutateAsync.mockResolvedValue({});
  mockSubmit.mockReturnValue({ mutateAsync, reset: jest.fn(), isPending: false, error: null });
  mockPerms.mockReturnValue({ hasPermission: () => true });
});

afterEach(() => {
  jest.runOnlyPendingTimers();
  jest.useRealTimers();
});

const renderScreen = () => render(<ScanProvider><ProductScanScreen /></ScanProvider>);
const scan = (code: string) => {
  const input = screen.getByTestId('wedge-input');
  fireEvent.change(input, { target: { value: code } });
  fireEvent.keyDown(input, { key: 'Enter' });
};

describe('ProductScanScreen', () => {
  it('shows the empty prompt before a scan', () => {
    mockCard.mockReturnValue({ data: undefined, isFetching: false, isError: false });
    renderScreen();
    expect(screen.getByText('Naskenujte štítek produktu')).toBeInTheDocument();
  });

  it('shows warehouse stock, reserve and last stock taking after a scan', () => {
    renderScreen();
    scan('KRE005015');
    expect(mockCard).toHaveBeenLastCalledWith('KRE005015');
    expect(screen.getByTestId('product-warehouse-stock')).toHaveTextContent('12');
    expect(screen.getByTestId('product-reserve')).toHaveTextContent('7');
    expect(screen.getByTestId('product-last-stock-taking')).toHaveTextContent('před 3 dny');
  });

  it('shows the Czech error for an unknown code', () => {
    mockCard.mockReturnValue({
      data: undefined, isFetching: false, isError: true, error: new Error('Produkt s kódem X nebyl nalezen'),
    });
    renderScreen();
    scan('X');
    expect(screen.getByTestId('terminal-error')).toHaveTextContent('Produkt s kódem X nebyl nalezen');
  });

  it('lists reserve boxes with summed quantities of exactly this product and opens a box', () => {
    renderScreen();
    scan('KRE005015');
    fireEvent.click(screen.getByTestId('product-reserve'));
    expect(mockBoxes).toHaveBeenLastCalledWith(expect.objectContaining({ state: 'Reserve', productCode: 'KRE005015' }));
    expect(screen.getByTestId('product-box-B001')).toHaveTextContent('7 ks');
    expect(screen.queryByTestId('product-box-B002')).not.toBeInTheDocument();
    fireEvent.click(screen.getByTestId('product-box-B001'));
    expect(mockBoxByCode).toHaveBeenLastCalledWith('B001');
    fireEvent.click(screen.getByTestId('product-back'));
    expect(screen.getByTestId('product-box-list')).toBeInTheDocument();
  });

  it('submits a hard stock taking and refreshes the card', async () => {
    renderScreen();
    scan('KRE005015');
    fireEvent.click(screen.getByTestId('product-stock-taking'));
    fireEvent.change(screen.getByTestId('stock-taking-input'), { target: { value: '8' } });
    fireEvent.click(screen.getByTestId('stock-taking-confirm'));
    await waitFor(() => expect(mutateAsync).toHaveBeenCalled());
    expect(mutateAsync).toHaveBeenCalledWith({ productCode: 'KRE005015', targetAmount: 8, softStockTaking: false });
    await waitFor(() => expect(mockInvalidate).toHaveBeenCalled());
    expect(screen.queryByTestId('stock-taking-sheet')).not.toBeInTheDocument();
  });

  it('submits a soft stock taking when the count equals the current e-shop stock', async () => {
    renderScreen();
    scan('KRE005015');
    fireEvent.click(screen.getByTestId('product-stock-taking'));
    fireEvent.click(screen.getByTestId('stock-taking-confirm'));
    await waitFor(() => expect(mutateAsync).toHaveBeenCalled());
    expect(mutateAsync).toHaveBeenCalledWith({ productCode: 'KRE005015', targetAmount: 10, softStockTaking: true });
  });

  it('hides the Inventura button without the stock-taking permission', () => {
    mockPerms.mockReturnValue({ hasPermission: () => false });
    renderScreen();
    scan('KRE005015');
    expect(screen.getByTestId('product-card')).toBeInTheDocument();
    expect(screen.queryByTestId('product-stock-taking')).not.toBeInTheDocument();
  });
});
