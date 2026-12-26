import { useQuery } from "@tanstack/react-query";
import { getAuthenticatedApiClient, QUERY_KEYS } from "../client";
import { ErrorCodes, GetTerminalProductCardResponse, SwaggerException } from "../generated/api-client";
import { handleApiError } from "../../utils/errorHandler";

export const terminalProductKeys = {
  card: (code: string | null) => [...QUERY_KEYS.catalog, "terminalProductCard", code] as const,
};

/**
 * The generated client throws SwaggerException for the backend's 404 (unknown product), so the
 * errorCode/params have to be recovered from the raw body to show the Czech message.
 */
function toReadableError(error: unknown): Error {
  if (error instanceof SwaggerException) {
    try {
      const body = JSON.parse(error.response);
      if (body && body.success === false && typeof body.errorCode === "string") {
        return new Error(
          handleApiError({
            success: false,
            errorCode: body.errorCode as ErrorCodes,
            params: body.params,
          }),
        );
      }
    } catch {
      // Not JSON — fall through to the original error.
    }
  }
  return error instanceof Error ? error : new Error(String(error));
}

/** Resolves a scanned label value (product code, or URL carrying it) to the Terminal product card. */
export const useTerminalProductCardQuery = (code: string | null) =>
  useQuery({
    queryKey: terminalProductKeys.card(code),
    queryFn: async (): Promise<GetTerminalProductCardResponse> => {
      try {
        return await getAuthenticatedApiClient().terminalProduct_GetProductCard(code!);
      } catch (error) {
        throw toReadableError(error);
      }
    },
    enabled: !!code,
    staleTime: 0, // a scan must always show current figures
    retry: false,
  });
