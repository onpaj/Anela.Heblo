import React, { useState } from "react";
import { AlertCircle, Edit2, Lightbulb, Loader2, Plus, Trash2 } from "lucide-react";
import { format } from "date-fns";
import type { ProductRecommendationDto } from "../../../../../api/generated/api-client";
import {
  useDeleteProductRecommendation,
  useProductRecommendations,
} from "../../../../../api/hooks/useProductRecommendations";
import { usePermissionsContext } from "../../../../../auth/PermissionsContext";
import { resolveSwaggerErrorMessage } from "../../../../../utils/errorHandler";
import RecommendationFormModal from "./RecommendationFormModal";
import { RECOMMENDATIONS_WRITE } from "./permissions";

const DATE_FORMAT = "d. M. yyyy";
const UNKNOWN_USER = "neznámý uživatel";
const DELETE_FAILED = "Doporučení se nepodařilo smazat.";
const LOAD_FAILED = "neznámá chyba";

const formatDate = (value: Date | string | undefined): string =>
  value ? format(new Date(value), DATE_FORMAT) : "";

interface RecommendationsTabProps {
  productCode: string;
}

type ModalState = { recommendation?: ProductRecommendationDto } | null;

const RecommendationsTab: React.FC<RecommendationsTabProps> = ({ productCode }) => {
  const { hasPermission } = usePermissionsContext();
  const canWrite = hasPermission(RECOMMENDATIONS_WRITE);
  const { data, isLoading, error } = useProductRecommendations(productCode);
  const deleteRecommendation = useDeleteProductRecommendation();
  const [modal, setModal] = useState<ModalState>(null);
  const [confirmDeleteId, setConfirmDeleteId] = useState<number | null>(null);
  const [deleteError, setDeleteError] = useState<string | null>(null);

  const items = data?.items ?? [];

  const handleDelete = async (id: number) => {
    setDeleteError(null);
    try {
      await deleteRecommendation.mutateAsync(id);
    } catch (err) {
      setDeleteError(resolveSwaggerErrorMessage(err) ?? DELETE_FAILED);
    } finally {
      setConfirmDeleteId(null);
    }
  };

  if (isLoading) {
    return (
      <div className="flex items-center justify-center h-64">
        <div className="flex items-center space-x-2">
          <Loader2 className="h-5 w-5 animate-spin text-indigo-500" />
          <div className="text-gray-500 dark:text-graphite-muted">Načítání doporučení...</div>
        </div>
      </div>
    );
  }

  if (error) {
    return (
      <div className="flex items-center justify-center h-64">
        <div className="flex items-center space-x-2 text-red-600 dark:text-red-400">
          <AlertCircle className="h-5 w-5" />
          <div>Chyba při načítání doporučení: {resolveSwaggerErrorMessage(error) ?? LOAD_FAILED}</div>
        </div>
      </div>
    );
  }

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between">
        <h3 className="text-lg font-medium text-gray-900 dark:text-graphite-text flex items-center">
          <Lightbulb className="h-5 w-5 mr-2 text-gray-500 dark:text-graphite-muted" />
          Doporučení pro rodinu {data?.productKey} ({items.length})
        </h3>
        {canWrite && (
          <button
            type="button"
            onClick={() => setModal({})}
            className="inline-flex items-center px-3 py-1.5 text-sm font-medium text-white bg-indigo-600 border border-transparent rounded-md hover:bg-indigo-700 focus:outline-none focus:ring-2 focus:ring-offset-2 focus:ring-indigo-500 transition-colors"
          >
            <Plus className="h-4 w-4 mr-1.5" />
            Přidat doporučení
          </button>
        )}
      </div>

      {deleteError && (
        <div role="alert" className="rounded-md bg-red-50 p-3 text-sm text-red-700 dark:bg-red-900/20 dark:text-red-400">
          {deleteError}
        </div>
      )}

      {items.length === 0 ? (
        <div className="text-center py-12 bg-gray-50 dark:bg-graphite-surface-2 rounded-lg">
          <Lightbulb className="h-12 w-12 mx-auto mb-3 text-gray-300 dark:text-graphite-faint" />
          <p className="text-gray-500 dark:text-graphite-muted">
            Zatím žádná doporučení pro tuto produktovou rodinu.
          </p>
        </div>
      ) : (
        <div className="space-y-3">
          {items.map((item) => (
            <div
              key={item.id}
              className="bg-white border border-gray-200 rounded-lg p-4 dark:bg-graphite-surface dark:border-graphite-border"
            >
              <div className="flex items-start justify-between">
                <p className="flex-1 whitespace-pre-wrap text-sm text-gray-900 dark:text-graphite-text">
                  {item.text}
                </p>
                {canWrite && (
                  <div className="ml-3 flex items-center space-x-2">
                    <button
                      type="button"
                      aria-label="Upravit doporučení"
                      title="Upravit doporučení"
                      onClick={() => setModal({ recommendation: item })}
                      className="text-gray-400 hover:text-gray-600 dark:text-graphite-faint dark:hover:text-graphite-muted"
                    >
                      <Edit2 className="h-4 w-4" />
                    </button>
                    <button
                      type="button"
                      aria-label="Smazat doporučení"
                      title="Smazat doporučení"
                      onClick={() => setConfirmDeleteId(item.id ?? null)}
                      className="text-gray-400 hover:text-red-600 dark:text-graphite-faint"
                    >
                      <Trash2 className="h-4 w-4" />
                    </button>
                  </div>
                )}
              </div>

              {item.keywords && item.keywords.length > 0 && (
                <div className="flex flex-wrap gap-1 mt-2">
                  {item.keywords.map((keyword) => (
                    <span
                      key={keyword}
                      className="inline-flex items-center px-2 py-0.5 rounded-full text-xs font-medium bg-gray-100 text-gray-700 dark:bg-graphite-surface-2 dark:text-graphite-muted"
                    >
                      {keyword}
                    </span>
                  ))}
                </div>
              )}

              <p className="mt-2 text-xs text-gray-500 dark:text-graphite-muted">
                Přidal(a) {item.createdByUsername ?? UNKNOWN_USER} {formatDate(item.createdAt)}
                {item.modifiedAt &&
                  ` · Upraveno ${item.modifiedByUsername ?? UNKNOWN_USER} ${formatDate(item.modifiedAt)}`}
              </p>

              {canWrite && item.id !== undefined && confirmDeleteId === item.id && (
                <div className="mt-2 flex items-center space-x-2 text-sm">
                  <span className="text-gray-700 dark:text-graphite-text">Opravdu smazat?</span>
                  <button
                    type="button"
                    onClick={() => handleDelete(item.id as number)}
                    disabled={deleteRecommendation.isPending}
                    className="rounded-md bg-red-600 px-3 py-1 text-xs font-medium text-white hover:bg-red-700 disabled:opacity-50"
                  >
                    Smazat
                  </button>
                  <button
                    type="button"
                    onClick={() => setConfirmDeleteId(null)}
                    className="rounded-md border border-gray-300 px-3 py-1 text-xs font-medium text-gray-700 hover:bg-gray-50 dark:border-graphite-border dark:text-graphite-muted dark:hover:bg-white/5"
                  >
                    Zrušit
                  </button>
                </div>
              )}
            </div>
          ))}
        </div>
      )}

      {modal && (
        <RecommendationFormModal
          productCode={productCode}
          recommendation={modal.recommendation}
          onClose={() => setModal(null)}
        />
      )}
    </div>
  );
};

export default RecommendationsTab;
