import React from "react";
import { renderHook, act, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { useUpdateManufactureOrderStatusMutation } from "../useManufactureOrders";
import { getAuthenticatedApiClient } from "../../client";
import {
  ManufactureOrderState,
  UpdateManufactureOrderStatusRequest,
} from "../../generated/api-client";

jest.mock("../../client", () => ({
  ...jest.requireActual("../../client"),
  getAuthenticatedApiClient: jest.fn(),
}));

const mockGetAuthenticatedApiClient =
  getAuthenticatedApiClient as jest.MockedFunction<
    typeof getAuthenticatedApiClient
  >;

const ORDER_ID = 42;
const detailKey = (id: number) => ["manufacture-orders", "detail", id];

const createDeferred = <T,>() => {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
};

const buildRequest = (
  newState: ManufactureOrderState,
): UpdateManufactureOrderStatusRequest =>
  ({ id: ORDER_ID, newState }) as unknown as UpdateManufactureOrderStatusRequest;

describe("useUpdateManufactureOrderStatusMutation", () => {
  let queryClient: QueryClient;
  let mockUpdateOrderStatus: jest.Mock;

  const wrapper = ({ children }: { children: React.ReactNode }) => (
    <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
  );

  beforeEach(() => {
    queryClient = new QueryClient({
      defaultOptions: {
        queries: { retry: false },
        mutations: { retry: false },
      },
    });
    mockUpdateOrderStatus = jest.fn();
    mockGetAuthenticatedApiClient.mockReturnValue({
      manufactureOrder_UpdateOrderStatus: mockUpdateOrderStatus,
    } as any);
  });

  afterEach(() => {
    queryClient.clear();
    jest.clearAllMocks();
  });

  it("optimistically updates the cached order state and keeps it after success", async () => {
    const previous = {
      order: { id: ORDER_ID, orderNumber: "MO-1", state: ManufactureOrderState.Planned },
    };
    queryClient.setQueryData(detailKey(ORDER_ID), previous);

    const deferred = createDeferred<{ success: boolean }>();
    mockUpdateOrderStatus.mockReturnValueOnce(deferred.promise);

    const { result } = renderHook(
      () => useUpdateManufactureOrderStatusMutation(),
      { wrapper },
    );

    act(() => {
      result.current.mutate(buildRequest(ManufactureOrderState.SemiProductManufactured));
    });

    // Optimistic update applied while the request is still in flight
    await waitFor(() =>
      expect(
        (queryClient.getQueryData(detailKey(ORDER_ID)) as any).order.state,
      ).toBe(ManufactureOrderState.SemiProductManufactured),
    );
    expect(mockUpdateOrderStatus).toHaveBeenCalledWith(
      ORDER_ID,
      expect.objectContaining({ id: ORDER_ID }),
    );

    await act(async () => {
      deferred.resolve({ success: true });
    });

    await waitFor(() => expect(result.current.isSuccess).toBe(true));

    const cached = queryClient.getQueryData(detailKey(ORDER_ID)) as any;
    expect(cached.order.state).toBe(ManufactureOrderState.SemiProductManufactured);
    // Other order fields are preserved by the optimistic merge
    expect(cached.order.orderNumber).toBe("MO-1");
    // Original snapshot object was not mutated
    expect(previous.order.state).toBe(ManufactureOrderState.Planned);
  });

  it("rolls the cache back to the previous order when the mutation fails", async () => {
    const previous = {
      order: { id: ORDER_ID, orderNumber: "MO-1", state: ManufactureOrderState.Planned },
    };
    queryClient.setQueryData(detailKey(ORDER_ID), previous);

    const deferred = createDeferred<never>();
    mockUpdateOrderStatus.mockReturnValueOnce(deferred.promise);

    const { result } = renderHook(
      () => useUpdateManufactureOrderStatusMutation(),
      { wrapper },
    );

    act(() => {
      result.current.mutate(buildRequest(ManufactureOrderState.SemiProductManufactured));
    });

    await waitFor(() =>
      expect(
        (queryClient.getQueryData(detailKey(ORDER_ID)) as any).order.state,
      ).toBe(ManufactureOrderState.SemiProductManufactured),
    );

    await act(async () => {
      deferred.reject(new Error("Server error"));
    });

    await waitFor(() => expect(result.current.isError).toBe(true));

    expect(queryClient.getQueryData(detailKey(ORDER_ID))).toEqual(previous);
    expect(
      (queryClient.getQueryData(detailKey(ORDER_ID)) as any).order.state,
    ).toBe(ManufactureOrderState.Planned);
  });

  it("does not crash and leaves the cache empty when the detail query has not loaded", async () => {
    mockUpdateOrderStatus.mockResolvedValueOnce({ success: true });

    const { result } = renderHook(
      () => useUpdateManufactureOrderStatusMutation(),
      { wrapper },
    );

    await act(async () => {
      await result.current.mutateAsync(
        buildRequest(ManufactureOrderState.SemiProductManufactured),
      );
    });

    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(queryClient.getQueryData(detailKey(ORDER_ID))).toBeUndefined();
  });

  it("does not write to the cache on error when nothing was cached before the mutation", async () => {
    mockUpdateOrderStatus.mockRejectedValueOnce(new Error("Server error"));

    const { result } = renderHook(
      () => useUpdateManufactureOrderStatusMutation(),
      { wrapper },
    );

    act(() => {
      result.current.mutate(buildRequest(ManufactureOrderState.SemiProductManufactured));
    });

    await waitFor(() => expect(result.current.isError).toBe(true));

    expect(result.current.error).toEqual(new Error("Server error"));
    expect(queryClient.getQueryData(detailKey(ORDER_ID))).toBeUndefined();
  });

  it("invalidates the order detail query after the mutation settles", async () => {
    queryClient.setQueryData(detailKey(ORDER_ID), {
      order: { id: ORDER_ID, state: ManufactureOrderState.Planned },
    });
    mockUpdateOrderStatus.mockResolvedValueOnce({ success: true });

    const { result } = renderHook(
      () => useUpdateManufactureOrderStatusMutation(),
      { wrapper },
    );

    await act(async () => {
      await result.current.mutateAsync(
        buildRequest(ManufactureOrderState.SemiProductManufactured),
      );
    });

    await waitFor(() =>
      expect(queryClient.getQueryState(detailKey(ORDER_ID))?.isInvalidated).toBe(true),
    );
  });
});
