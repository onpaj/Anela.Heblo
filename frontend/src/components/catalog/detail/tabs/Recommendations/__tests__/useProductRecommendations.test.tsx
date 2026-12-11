import React from "react";
import { renderHook, act } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { useDeleteProductRecommendation } from "../../../../../../api/hooks/useProductRecommendations";
import { getAuthenticatedApiClient } from "../../../../../../api/client";

jest.mock("../../../../../../api/client", () => ({
  getAuthenticatedApiClient: jest.fn(),
  QUERY_KEYS: { productRecommendations: ["productRecommendations"] },
}));

describe("recommendation mutation invalidation", () => {
  const setup = (deleteImpl: () => Promise<unknown>) => {
    (getAuthenticatedApiClient as jest.Mock).mockResolvedValue({
      productRecommendations_Delete: deleteImpl,
    });
    const queryClient = new QueryClient();
    const spy = jest.spyOn(queryClient, "invalidateQueries");
    const wrapper = ({ children }: { children: React.ReactNode }) => (
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    );
    const { result } = renderHook(() => useDeleteProductRecommendation(), { wrapper });
    return { result, spy };
  };

  it("invalidates the whole prefix on success", async () => {
    const { result, spy } = setup(() => Promise.resolve({}));
    await act(async () => {
      await result.current.mutateAsync(1);
    });
    expect(spy).toHaveBeenCalledWith({ queryKey: ["productRecommendations"] });
  });

  it("invalidates the list on error", async () => {
    const { result, spy } = setup(() => Promise.reject(new Error("gone")));
    await act(async () => {
      await result.current.mutateAsync(1).catch(() => undefined);
    });
    expect(spy).toHaveBeenCalledWith({
      queryKey: ["productRecommendations", "list"],
    });
  });
});
