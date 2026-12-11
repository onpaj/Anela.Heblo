import React, { useEffect, useState } from "react";
import { X } from "lucide-react";
import type { ProductRecommendationDto } from "../../../../../api/generated/api-client";
import {
  useCreateProductRecommendation,
  useUpdateProductRecommendation,
} from "../../../../../api/hooks/useProductRecommendations";
import { resolveSwaggerErrorMessage } from "../../../../../utils/errorHandler";
import KeywordChipInput from "./KeywordChipInput";

const MAX_TEXT_LENGTH = 4000;
const FALLBACK_ERROR = "Doporučení se nepodařilo uložit.";
const TITLE_ID = "recommendation-form-title";

interface RecommendationFormModalProps {
  productCode: string;
  recommendation?: ProductRecommendationDto;
  onClose: () => void;
}

const RecommendationFormModal: React.FC<RecommendationFormModalProps> = ({
  productCode,
  recommendation,
  onClose,
}) => {
  const isEdit = !!recommendation;
  const [text, setText] = useState(recommendation?.text ?? "");
  const [keywords, setKeywords] = useState<string[]>(recommendation?.keywords ?? []);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const create = useCreateProductRecommendation();
  const update = useUpdateProductRecommendation();
  const isPending = create.isPending || update.isPending;

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      // defaultPrevented: a child (e.g. the keyword suggestion list) already handled Escape
      if (e.key === "Escape" && !e.defaultPrevented && !isPending) onClose();
    };
    document.addEventListener("keydown", onKeyDown);
    return () => document.removeEventListener("keydown", onKeyDown);
  }, [onClose, isPending]);

  const handleSave = async () => {
    setErrorMessage(null);
    try {
      if (recommendation?.id !== undefined) {
        await update.mutateAsync({ id: recommendation.id, text: text.trim(), keywords });
      } else {
        await create.mutateAsync({ productCode, text: text.trim(), keywords });
      }
      onClose();
    } catch (error) {
      setErrorMessage(resolveSwaggerErrorMessage(error) ?? FALLBACK_ERROR);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-gray-600 bg-opacity-50 p-4">
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby={TITLE_ID}
        className="w-full max-w-2xl rounded-md border bg-white shadow-lg dark:border-graphite-border dark:bg-graphite-surface dark:shadow-soft-dark"
      >
        <div className="flex items-center justify-between border-b border-gray-200 p-4 dark:border-graphite-border">
          <h3 id={TITLE_ID} className="text-lg font-medium text-gray-900 dark:text-graphite-text">
            {isEdit ? "Upravit doporučení" : "Nové doporučení"}
          </h3>
          <button
            type="button"
            onClick={onClose}
            disabled={isPending}
            title="Zavřít (Esc)"
            aria-label="Zavřít"
            className="rounded p-1 text-gray-400 hover:bg-gray-100 hover:text-gray-600 dark:text-graphite-faint dark:hover:bg-white/10"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="space-y-4 p-4">
          <div>
            <label
              htmlFor="recommendation-text"
              className="mb-1 block text-sm font-medium text-gray-700 dark:text-graphite-muted"
            >
              Doporučení
            </label>
            <textarea
              id="recommendation-text"
              value={text}
              maxLength={MAX_TEXT_LENGTH}
              rows={6}
              autoFocus
              onChange={(e) => setText(e.target.value)}
              className="w-full rounded-md border border-gray-300 bg-white p-2 text-sm text-gray-900 focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500 dark:border-graphite-border dark:bg-graphite-surface dark:text-graphite-text"
            />
            <p className="mt-1 text-right text-xs text-gray-500 dark:text-graphite-muted">
              {text.length}/{MAX_TEXT_LENGTH}
            </p>
          </div>

          <div>
            <label
              htmlFor="recommendation-keywords"
              className="mb-1 block text-sm font-medium text-gray-700 dark:text-graphite-muted"
            >
              Klíčová slova
            </label>
            <KeywordChipInput value={keywords} onChange={setKeywords} />
          </div>

          {errorMessage && (
            <div
              role="alert"
              className="rounded-md bg-red-50 p-3 text-sm text-red-700 dark:bg-red-900/20 dark:text-red-400"
            >
              {errorMessage}
            </div>
          )}
        </div>

        <div className="flex justify-end space-x-2 border-t border-gray-200 p-4 dark:border-graphite-border">
          <button
            type="button"
            onClick={onClose}
            disabled={isPending}
            className="rounded-md border border-gray-300 bg-white px-4 py-2 text-sm font-medium text-gray-700 hover:bg-gray-50 dark:border-graphite-border dark:bg-graphite-surface dark:text-graphite-muted dark:hover:bg-white/5"
          >
            Zrušit
          </button>
          <button
            type="button"
            onClick={handleSave}
            disabled={!text.trim() || isPending}
            className="rounded-md bg-indigo-600 px-4 py-2 text-sm font-medium text-white hover:bg-indigo-700 disabled:opacity-50"
          >
            Uložit
          </button>
        </div>
      </div>
    </div>
  );
};

export default RecommendationFormModal;
