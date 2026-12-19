import { renderHook, act, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import React from "react";
import {
  useBackgroundTasks,
  useTaskHistory,
  useAllHistory,
  useTaskStatus,
  useForceRefreshTask,
  useRunHydrationTier,
} from "../useBackgroundRefresh";
import * as clientModule from "../../client";

jest.mock("../../client", () => ({
  getAuthenticatedApiClient: jest.fn(),
  QUERY_KEYS: {
    backgroundRefresh: ["backgroundRefresh"],
  },
}));

const mockGetAuthenticatedApiClient =
  clientModule.getAuthenticatedApiClient as jest.MockedFunction<
    typeof clientModule.getAuthenticatedApiClient
  >;

const BASE_URL = "http://localhost:5001";
const mockFetch = jest.fn();

const okResponse = (body: unknown) => ({
  ok: true,
  status: 200,
  json: jest.fn().mockResolvedValue(body),
});

const errorResponse = (status: number, body?: unknown) => ({
  ok: false,
  status,
  json:
    body === undefined
      ? jest.fn().mockRejectedValue(new SyntaxError("Unexpected token < in JSON"))
      : jest.fn().mockResolvedValue(body),
});

let queryClient: QueryClient;

const wrapper = ({ children }: { children: React.ReactNode }) =>
  React.createElement(QueryClientProvider, { client: queryClient }, children);

beforeEach(() => {
  jest.clearAllMocks();
  queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false, refetchInterval: false },
      mutations: { retry: false },
    },
  });
  mockGetAuthenticatedApiClient.mockResolvedValue({
    baseUrl: BASE_URL,
    http: { fetch: mockFetch },
  } as any);
});

afterEach(() => {
  queryClient.clear();
});

const getRequest = {
  method: "GET",
  headers: { Accept: "application/json" },
};

const postRequest = {
  method: "POST",
  headers: { Accept: "application/json" },
};

describe("useBackgroundTasks", () => {
  it("fetches tasks from the absolute tasks URL", async () => {
    const tasks = [{ taskId: "catalog" }];
    mockFetch.mockResolvedValue(okResponse(tasks));

    const { result } = renderHook(() => useBackgroundTasks(), { wrapper });

    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(result.current.data).toEqual(tasks);
    expect(mockFetch).toHaveBeenCalledWith(
      `${BASE_URL}/api/backgroundrefresh/tasks`,
      getRequest,
    );
  });

  it("surfaces an error with the HTTP status when the response is not ok", async () => {
    mockFetch.mockResolvedValue(errorResponse(500));

    const { result } = renderHook(() => useBackgroundTasks(), { wrapper });

    await waitFor(() => expect(result.current.isError).toBe(true));
    expect((result.current.error as Error).message).toBe(
      "Failed to fetch background tasks: 500",
    );
  });
});

describe("useTaskHistory", () => {
  it("does not fetch when taskId is null", () => {
    renderHook(() => useTaskHistory(null), { wrapper });
    expect(mockFetch).not.toHaveBeenCalled();
  });

  it("fetches history with an encoded taskId and maxRecords", async () => {
    const history = [{ id: "1" }];
    mockFetch.mockResolvedValue(okResponse(history));

    const { result } = renderHook(() => useTaskHistory("a/b c", 20), {
      wrapper,
    });

    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(result.current.data).toEqual(history);
    expect(mockFetch).toHaveBeenCalledWith(
      `${BASE_URL}/api/backgroundrefresh/tasks/a%2Fb%20c/history?maxRecords=20`,
      getRequest,
    );
  });

  it("uses the default maxRecords of 50", async () => {
    mockFetch.mockResolvedValue(okResponse([]));

    const { result } = renderHook(() => useTaskHistory("catalog"), { wrapper });

    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(mockFetch).toHaveBeenCalledWith(
      `${BASE_URL}/api/backgroundrefresh/tasks/catalog/history?maxRecords=50`,
      getRequest,
    );
  });

  it("surfaces an error with the HTTP status when the response is not ok", async () => {
    mockFetch.mockResolvedValue(errorResponse(404));

    const { result } = renderHook(() => useTaskHistory("catalog"), { wrapper });

    await waitFor(() => expect(result.current.isError).toBe(true));
    expect((result.current.error as Error).message).toBe(
      "Failed to fetch task history: 404",
    );
  });
});

describe("useAllHistory", () => {
  it("fetches all history with the default maxRecords of 100", async () => {
    const history = [{ id: "1" }, { id: "2" }];
    mockFetch.mockResolvedValue(okResponse(history));

    const { result } = renderHook(() => useAllHistory(), { wrapper });

    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(result.current.data).toEqual(history);
    expect(mockFetch).toHaveBeenCalledWith(
      `${BASE_URL}/api/backgroundrefresh/history?maxRecords=100`,
      getRequest,
    );
  });

  it("surfaces an error with the HTTP status when the response is not ok", async () => {
    mockFetch.mockResolvedValue(errorResponse(503));

    const { result } = renderHook(() => useAllHistory(25), { wrapper });

    await waitFor(() => expect(result.current.isError).toBe(true));
    expect((result.current.error as Error).message).toBe(
      "Failed to fetch all history: 503",
    );
  });
});

describe("useTaskStatus", () => {
  it("does not fetch when taskId is null", () => {
    renderHook(() => useTaskStatus(null), { wrapper });
    expect(mockFetch).not.toHaveBeenCalled();
  });

  it("fetches status for an encoded taskId", async () => {
    const status = { taskId: "a/b", isRunning: false };
    mockFetch.mockResolvedValue(okResponse(status));

    const { result } = renderHook(() => useTaskStatus("a/b"), { wrapper });

    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(result.current.data).toEqual(status);
    expect(mockFetch).toHaveBeenCalledWith(
      `${BASE_URL}/api/backgroundrefresh/tasks/a%2Fb/status`,
      getRequest,
    );
  });

  it("surfaces an error with the HTTP status when the response is not ok", async () => {
    mockFetch.mockResolvedValue(errorResponse(500));

    const { result } = renderHook(() => useTaskStatus("catalog"), { wrapper });

    await waitFor(() => expect(result.current.isError).toBe(true));
    expect((result.current.error as Error).message).toBe(
      "Failed to fetch task status: 500",
    );
  });
});

describe.each([
  {
    name: "useForceRefreshTask",
    useHook: useForceRefreshTask,
    arg: "a/b" as any,
    url: `${BASE_URL}/api/backgroundrefresh/tasks/a%2Fb/force-refresh`,
    fallbackMessage: "Failed to force refresh task: 500",
  },
  {
    name: "useRunHydrationTier",
    useHook: useRunHydrationTier,
    arg: 2 as any,
    url: `${BASE_URL}/api/backgroundrefresh/tiers/2/run`,
    fallbackMessage: "Failed to run hydration tier 2: 500",
  },
])("$name", ({ useHook, arg, url, fallbackMessage }) => {
  it("POSTs to the absolute URL and invalidates background refresh queries on success", async () => {
    mockFetch.mockResolvedValue(okResponse({}));
    const invalidateSpy = jest.spyOn(queryClient, "invalidateQueries");

    const { result } = renderHook(() => (useHook as any)(), { wrapper });

    await act(async () => {
      await result.current.mutateAsync(arg);
    });

    expect(mockFetch).toHaveBeenCalledWith(url, postRequest);
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: ["backgroundRefresh"],
    });
  });

  it("uses the server-provided error message from a JSON error body", async () => {
    mockFetch.mockResolvedValue(
      errorResponse(409, { error: "Task is already running" }),
    );
    const invalidateSpy = jest.spyOn(queryClient, "invalidateQueries");

    const { result } = renderHook(() => (useHook as any)(), { wrapper });

    await act(async () => {
      await expect(result.current.mutateAsync(arg)).rejects.toThrow(
        "Task is already running",
      );
    });
    expect(invalidateSpy).not.toHaveBeenCalled();
  });

  it("falls back to the HTTP status message when the JSON error body has no error field", async () => {
    mockFetch.mockResolvedValue(errorResponse(500, {}));

    const { result } = renderHook(() => (useHook as any)(), { wrapper });

    await act(async () => {
      await expect(result.current.mutateAsync(arg)).rejects.toThrow(
        fallbackMessage,
      );
    });
  });

  it("falls back to the HTTP status message when the error body is not JSON", async () => {
    mockFetch.mockResolvedValue(errorResponse(500));

    const { result } = renderHook(() => (useHook as any)(), { wrapper });

    await act(async () => {
      await expect(result.current.mutateAsync(arg)).rejects.toThrow(
        fallbackMessage,
      );
    });
  });
});
