import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { getAuthenticatedApiClient, QUERY_KEYS } from "../client";
import {
  CreateProductRecommendationRequest,
  UpdateProductRecommendationRequest,
} from "../generated/api-client";

const KEYWORDS_STALE_TIME_MS = 60_000;

export const useProductRecommendations = (productCode: string) => {
  return useQuery({
    queryKey: [...QUERY_KEYS.productRecommendations, "list", productCode],
    queryFn: async () => {
      const client = await getAuthenticatedApiClient();
      return await client.productRecommendations_GetRecommendations(productCode);
    },
    enabled: !!productCode,
  });
};

export const useRecommendationKeywords = (search: string, enabled = true) => {
  return useQuery({
    queryKey: [...QUERY_KEYS.productRecommendations, "keywords", search],
    queryFn: async () => {
      const client = await getAuthenticatedApiClient();
      return await client.productRecommendations_GetKeywords(search);
    },
    staleTime: KEYWORDS_STALE_TIME_MS,
    placeholderData: keepPreviousData,
    enabled,
  });
};

/** Shared invalidation: on success refresh list + keywords, on error still refresh the list. */
const useInvalidationCallbacks = () => {
  const queryClient = useQueryClient();
  return {
    onSuccess: () =>
      queryClient.invalidateQueries({
        queryKey: QUERY_KEYS.productRecommendations,
      }),
    onError: () =>
      queryClient.invalidateQueries({
        queryKey: [...QUERY_KEYS.productRecommendations, "list"],
      }),
  };
};

export const useCreateProductRecommendation = () => {
  const callbacks = useInvalidationCallbacks();
  return useMutation({
    mutationFn: async (vars: {
      productCode: string;
      text: string;
      keywords: string[];
    }) => {
      const client = await getAuthenticatedApiClient();
      return await client.productRecommendations_Create(
        new CreateProductRecommendationRequest(vars),
      );
    },
    ...callbacks,
  });
};

export const useUpdateProductRecommendation = () => {
  const callbacks = useInvalidationCallbacks();
  return useMutation({
    mutationFn: async (vars: { id: number; text: string; keywords: string[] }) => {
      const client = await getAuthenticatedApiClient();
      return await client.productRecommendations_Update(
        vars.id,
        new UpdateProductRecommendationRequest({
          text: vars.text,
          keywords: vars.keywords,
        }),
      );
    },
    ...callbacks,
  });
};

export const useDeleteProductRecommendation = () => {
  const callbacks = useInvalidationCallbacks();
  return useMutation({
    mutationFn: async (id: number) => {
      const client = await getAuthenticatedApiClient();
      return await client.productRecommendations_Delete(id);
    },
    ...callbacks,
  });
};
