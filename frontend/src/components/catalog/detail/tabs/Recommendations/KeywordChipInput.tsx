import React, { useState } from "react";
import { X } from "lucide-react";
import { useRecommendationKeywords } from "../../../../../api/hooks/useProductRecommendations";

export const MAX_KEYWORDS = 20;
const MAX_KEYWORD_LENGTH = 50;

interface KeywordChipInputProps {
  value: string[];
  onChange: (next: string[]) => void;
}

const KeywordChipInput: React.FC<KeywordChipInputProps> = ({ value, onChange }) => {
  const [input, setInput] = useState("");
  const [isFocused, setIsFocused] = useState(false);
  const { data } = useRecommendationKeywords(input.trim());

  const isFull = value.length >= MAX_KEYWORDS;
  const isChosen = (k: string) =>
    value.some((v) => v.toLowerCase() === k.toLowerCase());

  const commit = (raw: string) => {
    const keyword = raw.trim();
    setInput("");
    if (!keyword || isFull || isChosen(keyword)) return;
    onChange([...value, keyword]);
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "Enter" || e.key === ",") {
      e.preventDefault();
      commit(input);
    } else if (e.key === "Backspace" && input === "" && value.length > 0) {
      onChange(value.slice(0, -1));
    }
  };

  const suggestions = (data?.keywords ?? []).filter((k) => !isChosen(k));

  return (
    <div className="relative">
      <div className="flex flex-wrap items-center gap-1 rounded-md border border-gray-300 bg-white p-2 dark:border-graphite-border dark:bg-graphite-surface">
        {value.map((keyword) => (
          <span
            key={keyword}
            className="inline-flex items-center rounded-full bg-indigo-50 px-2 py-0.5 text-xs font-medium text-indigo-700 dark:bg-graphite-surface-2 dark:text-graphite-accent"
          >
            {keyword}
            <button
              type="button"
              aria-label={`Odebrat ${keyword}`}
              onClick={() => onChange(value.filter((v) => v !== keyword))}
              className="ml-1 hover:text-indigo-900 dark:hover:text-graphite-text"
            >
              <X className="h-3 w-3" />
            </button>
          </span>
        ))}
        <input
          id="recommendation-keywords"
          aria-label="Klíčová slova"
          type="text"
          value={input}
          maxLength={MAX_KEYWORD_LENGTH}
          onChange={(e) => setInput(e.target.value)}
          onKeyDown={handleKeyDown}
          onFocus={() => setIsFocused(true)}
          onBlur={() => {
            setIsFocused(false);
            commit(input);
          }}
          className="min-w-[8rem] flex-1 border-0 bg-transparent p-0 text-sm text-gray-900 focus:outline-none focus:ring-0 dark:text-graphite-text"
        />
      </div>
      {isFull && (
        <p className="mt-1 text-xs text-gray-500 dark:text-graphite-muted">
          {MAX_KEYWORDS}/{MAX_KEYWORDS}
        </p>
      )}
      {isFocused && !isFull && suggestions.length > 0 && (
        <ul
          role="listbox"
          className="absolute z-10 mt-1 max-h-40 w-full overflow-y-auto rounded-md border border-gray-200 bg-white shadow-lg dark:border-graphite-border dark:bg-graphite-surface"
        >
          {suggestions.map((keyword) => (
            <li
              key={keyword}
              role="option"
              aria-selected={false}
              // mousedown keeps input focus so the list does not close before the click lands
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => commit(keyword)}
              className="cursor-pointer px-3 py-1.5 text-sm text-gray-700 hover:bg-gray-50 dark:text-graphite-text dark:hover:bg-white/5"
            >
              {keyword}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
};

export default KeywordChipInput;
