import { renderHook, waitFor, act } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import React from 'react';
import { useStockTakingHistory, useSubmitStockTaking } from '../useStockTaking';
import { getAuthenticatedApiClient, QUERY_KEYS } from '../../client';

// Mock the API client (keep real QUERY_KEYS so cache keys match production)
jest.mock('../../client', () => ({
  ...jest.requireActual('../../client'),
  getAuthenticatedApiClient: jest.fn(),
}));

const mockShowError = jest.fn();
jest.mock('../../../contexts/ToastContext', () => ({
  useToast: () => ({ showError: mockShowError, showSuccess: jest.fn(), showInfo: jest.fn() }),
}));
const mockGetAuthenticatedApiClient = getAuthenticatedApiClient as jest.MockedFunction<typeof getAuthenticatedApiClient>;

const createWrapper = () => {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: {
        retry: false,
      },
    },
  });
  
  return ({ children }: { children: React.ReactNode }) => (
    <QueryClientProvider client={queryClient}>
      {children}
    </QueryClientProvider>
  );
};

describe('useStockTakingHistory', () => {
  beforeEach(() => {
    jest.clearAllMocks();
  });

  const mockApiClient = {
    stockTaking_GetStockTakingHistory: jest.fn(),
  };

  it('should not execute query when productCode is not provided', async () => {
    const { result } = renderHook(
      () => useStockTakingHistory({ productCode: undefined }),
      { wrapper: createWrapper() }
    );

    expect(result.current.data).toBeUndefined();
    expect(result.current.isLoading).toBe(false);
    expect(mockApiClient.stockTaking_GetStockTakingHistory).not.toHaveBeenCalled();
  });

  it('should not execute query when productCode is empty string', async () => {
    const { result } = renderHook(
      () => useStockTakingHistory({ productCode: '' }),
      { wrapper: createWrapper() }
    );

    expect(result.current.data).toBeUndefined();
    expect(result.current.isLoading).toBe(false);
    expect(mockApiClient.stockTaking_GetStockTakingHistory).not.toHaveBeenCalled();
  });

  it('should execute query when valid productCode is provided', async () => {
    // Set up the mock
    mockGetAuthenticatedApiClient.mockReturnValue(mockApiClient);
    
    const mockHistoryData = {
      items: [
        {
          date: '2024-01-15T10:30:00Z',
          previousAmount: 10,
          newAmount: 15,
          userId: 'user1',
          reason: 'Manual adjustment'
        },
        {
          date: '2024-01-10T14:20:00Z',
          previousAmount: 5,
          newAmount: 10,
          userId: 'user2',
          reason: 'Inventory count'
        }
      ],
      totalCount: 2,
      pageNumber: 1,
      pageSize: 20,
      totalPages: 1
    };

    mockApiClient.stockTaking_GetStockTakingHistory.mockResolvedValueOnce(mockHistoryData);

    const { result } = renderHook(
      () => useStockTakingHistory({ 
        productCode: 'TEST-PRODUCT',
        pageNumber: 1,
        pageSize: 20,
        sortBy: 'date',
        sortDescending: true
      }),
      { wrapper: createWrapper() }
    );

    expect(result.current.isLoading).toBe(true);

    await waitFor(() => {
      expect(result.current.isLoading).toBe(false);
    });

    expect(result.current.data).toEqual(mockHistoryData);
    expect(mockApiClient.stockTaking_GetStockTakingHistory).toHaveBeenCalledWith(
      'TEST-PRODUCT',
      1,
      20,
      'date',
      true
    );
  });

  it('should use default parameters correctly', async () => {
    // Set up the mock
    mockGetAuthenticatedApiClient.mockReturnValue(mockApiClient);
    
    const mockHistoryData = {
      items: [],
      totalCount: 0,
      pageNumber: 1,
      pageSize: 20,
      totalPages: 0
    };

    mockApiClient.stockTaking_GetStockTakingHistory.mockResolvedValueOnce(mockHistoryData);

    const { result } = renderHook(
      () => useStockTakingHistory({ productCode: 'TEST-PRODUCT' }),
      { wrapper: createWrapper() }
    );

    await waitFor(() => {
      expect(result.current.isLoading).toBe(false);
    });

    expect(mockApiClient.stockTaking_GetStockTakingHistory).toHaveBeenCalledWith(
      'TEST-PRODUCT',
      1,        // Default pageNumber
      20,       // Default pageSize
      'date',   // Default sortBy
      true      // Default sortDescending
    );
  });

  it('should handle API errors correctly', async () => {
    // Set up the mock
    mockGetAuthenticatedApiClient.mockReturnValue(mockApiClient);
    
    const mockError = new Error('Product not found');
    mockApiClient.stockTaking_GetStockTakingHistory.mockRejectedValueOnce(mockError);

    const { result } = renderHook(
      () => useStockTakingHistory({ productCode: 'NONEXISTENT-PRODUCT' }),
      { wrapper: createWrapper() }
    );

    await waitFor(() => {
      expect(result.current.isError).toBe(true);
    });

    expect(result.current.error).toEqual(mockError);
    expect(result.current.data).toBeUndefined();
  });

  it('should handle custom pagination parameters', async () => {
    // Set up the mock
    mockGetAuthenticatedApiClient.mockReturnValue(mockApiClient);
    
    const mockHistoryData = {
      items: [
        {
          date: '2024-01-12T08:45:00Z',
          previousAmount: 20,
          newAmount: 25,
          userId: 'user3',
          reason: 'Stock adjustment'
        }
      ],
      totalCount: 15,
      pageNumber: 3,
      pageSize: 5,
      totalPages: 3
    };

    mockApiClient.stockTaking_GetStockTakingHistory.mockResolvedValueOnce(mockHistoryData);

    const { result } = renderHook(
      () => useStockTakingHistory({ 
        productCode: 'TEST-PRODUCT-2',
        pageNumber: 3,
        pageSize: 5,
        sortBy: 'newamount',
        sortDescending: false
      }),
      { wrapper: createWrapper() }
    );

    await waitFor(() => {
      expect(result.current.isLoading).toBe(false);
    });

    expect(result.current.data).toEqual(mockHistoryData);
    expect(mockApiClient.stockTaking_GetStockTakingHistory).toHaveBeenCalledWith(
      'TEST-PRODUCT-2',
      3,
      5,
      'newamount',
      false
    );
  });

  it('should have correct cache configuration', async () => {
    // Set up the mock
    mockGetAuthenticatedApiClient.mockReturnValue(mockApiClient);
    
    const mockHistoryData = {
      items: [],
      totalCount: 0,
      pageNumber: 1,
      pageSize: 20,
      totalPages: 0
    };

    mockApiClient.stockTaking_GetStockTakingHistory.mockResolvedValueOnce(mockHistoryData);

    const { result } = renderHook(
      () => useStockTakingHistory({ productCode: 'TEST-PRODUCT' }),
      { wrapper: createWrapper() }
    );

    await waitFor(() => {
      expect(result.current.isLoading).toBe(false);
    });

    // The hook should be configured with proper stale time and gc time
    // This is more of an implementation detail, but we can verify the query executed
    expect(mockApiClient.stockTaking_GetStockTakingHistory).toHaveBeenCalled();
    expect(result.current.data).toEqual(mockHistoryData);
  });

  it('should re-execute query when productCode changes', async () => {
    // Set up the mock
    mockGetAuthenticatedApiClient.mockReturnValue(mockApiClient);
    
    const mockHistoryData1 = {
      items: [{ date: '2024-01-15T10:30:00Z', previousAmount: 10, newAmount: 15, userId: 'user1', reason: 'Test 1' }],
      totalCount: 1,
      pageNumber: 1,
      pageSize: 20,
      totalPages: 1
    };

    const mockHistoryData2 = {
      items: [{ date: '2024-01-16T11:30:00Z', previousAmount: 20, newAmount: 25, userId: 'user2', reason: 'Test 2' }],
      totalCount: 1,
      pageNumber: 1,
      pageSize: 20,
      totalPages: 1
    };

    mockApiClient.stockTaking_GetStockTakingHistory
      .mockResolvedValueOnce(mockHistoryData1)
      .mockResolvedValueOnce(mockHistoryData2);

    const { result, rerender } = renderHook(
      ({ productCode }: { productCode: string }) => useStockTakingHistory({ productCode }),
      { 
        wrapper: createWrapper(),
        initialProps: { productCode: 'PRODUCT-1' }
      }
    );

    await waitFor(() => {
      expect(result.current.isLoading).toBe(false);
    });

    expect(result.current.data).toEqual(mockHistoryData1);
    expect(mockApiClient.stockTaking_GetStockTakingHistory).toHaveBeenCalledWith(
      'PRODUCT-1', 1, 20, 'date', true
    );

    // Change productCode
    rerender({ productCode: 'PRODUCT-2' });

    await waitFor(() => {
      expect(result.current.data).toEqual(mockHistoryData2);
    });

    expect(mockApiClient.stockTaking_GetStockTakingHistory).toHaveBeenCalledWith(
      'PRODUCT-2', 1, 20, 'date', true
    );
    expect(mockApiClient.stockTaking_GetStockTakingHistory).toHaveBeenCalledTimes(2);
  });

  it('should not execute query when productCode changes from valid to invalid', async () => {
    // Set up the mock
    mockGetAuthenticatedApiClient.mockReturnValue(mockApiClient);
    
    const mockHistoryData = {
      items: [],
      totalCount: 0,
      pageNumber: 1,
      pageSize: 20,
      totalPages: 0
    };

    mockApiClient.stockTaking_GetStockTakingHistory.mockResolvedValueOnce(mockHistoryData);

    const { result, rerender } = renderHook(
      ({ productCode }: { productCode: string | undefined }) => useStockTakingHistory({ productCode }),
      { 
        wrapper: createWrapper(),
        initialProps: { productCode: 'VALID-PRODUCT' }
      }
    );

    await waitFor(() => {
      expect(result.current.isLoading).toBe(false);
    });

    expect(result.current.data).toEqual(mockHistoryData);
    expect(mockApiClient.stockTaking_GetStockTakingHistory).toHaveBeenCalledTimes(1);

    // Change productCode to undefined
    rerender({ productCode: undefined });

    // Should not trigger another API call
    expect(mockApiClient.stockTaking_GetStockTakingHistory).toHaveBeenCalledTimes(1);
    
    // The query should be disabled, but previous data might still be available depending on implementation
    expect(result.current.isLoading).toBe(false);
  });
});
describe('useSubmitStockTaking', () => {
  const PRODUCT_CODE = 'PROD-001';
  const OTHER_CODE = 'PROD-002';
  const detailKey = [...QUERY_KEYS.catalog, 'detail', PRODUCT_CODE, 1];
  const inventoryKey = [...QUERY_KEYS.catalog, 'inventory', { page: 1 }];

  const initialDetail = {
    item: {
      productCode: PRODUCT_CODE,
      stock: { available: 10, eshop: 10, erp: 7 },
    },
  };

  const initialInventory = {
    items: [
      { productCode: PRODUCT_CODE, stock: { available: 10, eshop: 10, erp: 7 } },
      { productCode: OTHER_CODE, stock: { available: 3, eshop: 3, erp: 3 } },
    ],
  };

  let queryClient: QueryClient;
  let submitMock: jest.Mock;

  const wrapper = ({ children }: { children: React.ReactNode }) => (
    <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
  );

  beforeEach(() => {
    jest.clearAllMocks();
    queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false }, mutations: { retry: false } },
    });
    submitMock = jest.fn().mockResolvedValue({ productCode: PRODUCT_CODE });
    mockGetAuthenticatedApiClient.mockReturnValue({
      stockTaking_SubmitStockTaking: submitMock,
    } as any);

    queryClient.setQueryData(detailKey, initialDetail);
    queryClient.setQueryData(inventoryKey, initialInventory);
  });

  it('hard stock-taking updates the catalog detail and inventory caches with the target amount', async () => {
    const { result } = renderHook(() => useSubmitStockTaking(), { wrapper });

    await act(async () => {
      await result.current.mutateAsync({
        productCode: PRODUCT_CODE,
        targetAmount: 42,
        softStockTaking: false,
      });
    });

    const detail: any = queryClient.getQueryData(detailKey);
    expect(detail.item.stock).toEqual({ available: 42, eshop: 42, erp: 7 });

    const inventory: any = queryClient.getQueryData(inventoryKey);
    expect(inventory.items[0].stock).toEqual({ available: 42, eshop: 42, erp: 7 });
    // Other products untouched
    expect(inventory.items[1]).toEqual(initialInventory.items[1]);

    expect(submitMock).toHaveBeenCalledTimes(1);
    expect(submitMock.mock.calls[0][0]).toMatchObject({
      productCode: PRODUCT_CODE,
      targetAmount: 42,
      softStockTaking: false,
    });
  });

  it('treats an omitted softStockTaking flag as hard stock-taking', async () => {
    const { result } = renderHook(() => useSubmitStockTaking(), { wrapper });

    await act(async () => {
      await result.current.mutateAsync({ productCode: PRODUCT_CODE, targetAmount: 5 });
    });

    const detail: any = queryClient.getQueryData(detailKey);
    expect(detail.item.stock.available).toBe(5);
    expect(detail.item.stock.eshop).toBe(5);
    expect(submitMock.mock.calls[0][0]).toMatchObject({ softStockTaking: false });
  });

  it('soft stock-taking does not write to the catalog caches', async () => {
    const setQueryDataSpy = jest.spyOn(queryClient, 'setQueryData');
    const setQueriesDataSpy = jest.spyOn(queryClient, 'setQueriesData');
    const { result } = renderHook(() => useSubmitStockTaking(), { wrapper });

    await act(async () => {
      await result.current.mutateAsync({
        productCode: PRODUCT_CODE,
        targetAmount: 42,
        softStockTaking: true,
      });
    });

    expect(setQueryDataSpy).not.toHaveBeenCalled();
    expect(setQueriesDataSpy).not.toHaveBeenCalled();
    expect(queryClient.getQueryData(detailKey)).toEqual(initialDetail);
    expect(queryClient.getQueryData(inventoryKey)).toEqual(initialInventory);
    expect(submitMock.mock.calls[0][0]).toMatchObject({ softStockTaking: true });
  });

  it('invalidates catalog queries after both soft and hard stock-taking', async () => {
    const invalidateSpy = jest.spyOn(queryClient, 'invalidateQueries');
    const { result } = renderHook(() => useSubmitStockTaking(), { wrapper });

    await act(async () => {
      await result.current.mutateAsync({
        productCode: PRODUCT_CODE,
        targetAmount: 1,
        softStockTaking: true,
      });
    });

    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: [...QUERY_KEYS.catalog] });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [...QUERY_KEYS.catalog, 'detail', PRODUCT_CODE],
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [...QUERY_KEYS.catalog, 'inventory'],
    });
  });

  it('on error does not touch the cache and shows an error toast', async () => {
    submitMock.mockRejectedValueOnce(new Error('Server exploded'));
    const setQueryDataSpy = jest.spyOn(queryClient, 'setQueryData');
    const setQueriesDataSpy = jest.spyOn(queryClient, 'setQueriesData');
    const invalidateSpy = jest.spyOn(queryClient, 'invalidateQueries');
    const { result } = renderHook(() => useSubmitStockTaking(), { wrapper });

    act(() => {
      result.current.mutate({
        productCode: PRODUCT_CODE,
        targetAmount: 42,
        softStockTaking: false,
      });
    });

    await waitFor(() => expect(result.current.isError).toBe(true));

    expect(setQueryDataSpy).not.toHaveBeenCalled();
    expect(setQueriesDataSpy).not.toHaveBeenCalled();
    expect(invalidateSpy).not.toHaveBeenCalled();
    expect(queryClient.getQueryData(detailKey)).toEqual(initialDetail);
    expect(queryClient.getQueryData(inventoryKey)).toEqual(initialInventory);
    expect(mockShowError).toHaveBeenCalledWith(
      'Chyba při inventarizaci',
      'Server exploded',
      { duration: 5000 }
    );
  });
});
