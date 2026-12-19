import React, { useEffect, useState } from "react";
import { X } from "lucide-react";
import { useRecommendationKeywords } from "../../../../../api/hooks/useProductRecommendations";

export const MAX_KEYWORDS = 20;
const MAX_KEYWORD_LENGTH = 50;
const SEARCH_DEBOUNCE_MS = 250;
const INPUT_ID = "recommendation-keywords";
const LISTBOX_ID = "recommendation-keywords-listbox";
const NO_ACTIVE_OPTION = -1;

interface KeywordChipInputProps {
  value: string[];
  onChange: (next: string[]) => void;
}

const useDebouncedValue = (value: string, delayMs: number): string => {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delayMs);
    return () => clearTimeout(timer);
  }, [value, delayMs]);
  return debounced;
};

const optionId = (index: number) => `${LISTBOX_ID}-option-${index}`;

const KeywordChipInput: React.FC<KeywordChipInputProps> = ({ value, onChange }) => {
  const [input, setInput] = useState("");
  const [isFocused, setIsFocused] = useState(false);
  const [isListDismissed, setIsListDismissed] = useState(false);
  const [activeIndex, setActiveIndex] = useState(NO_ACTIVE_OPTION);

  const isFull = value.length >= MAX_KEYWORDS;
  const search = useDebouncedValue(input.trim(), SEARCH_DEBOUNCE_MS);
  const { data } = useRecommendationKeywords(search, isFocused && !isFull);

  const isChosen = (k: string) =>
    value.some((v) => v.toLowerCase() === k.toLowerCase());
  const suggestions = (data?.keywords ?? []).filter((k) => !isChosen(k));
  const isListOpen = isFocused && !isFull && !isListDismissed && suggestions.length > 0;

  const resetList = () => {
    setActiveIndex(NO_ACTIVE_OPTION);
    setIsListDismissed(false);
  };

  const commit = (raw: string) => {
    const keyword = raw.trim();
    // Keep the typed text when the list is full so nothing is silently discarded.
    if (keyword && isFull) return;
    setInput("");
    resetList();
    if (!keyword || isChosen(keyword)) return;
    onChange([...value, keyword]);
  };

  const moveActive = (step: number) => {
    if (!isListOpen) return;
    setActiveIndex((current) => {
      const next = current + step;
      if (next < 0) return suggestions.length - 1;
      return next >= suggestions.length ? 0 : next;
    });
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    switch (e.key) {
      case "ArrowDown":
      case "ArrowUp":
        e.preventDefault();
        moveActive(e.key === "ArrowDown" ? 1 : -1);
        return;
      case "Escape":
        if (!isListOpen) return;
        // preventDefault tells the surrounding modal this Escape was handled here.
        e.preventDefault();
        setIsListDismissed(true);
        setActiveIndex(NO_ACTIVE_OPTION);
        return;
      case "Enter":
      case ",": {
        e.preventDefault();
        const highlighted = isListOpen ? suggestions[activeIndex] : undefined;
        commit(highlighted ?? input);
        return;
      }
      case "Backspace":
        if (input === "" && value.length > 0) onChange(value.slice(0, -1));
        return;
    }
  };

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
          id={INPUT_ID}
          aria-label="Klíčová slova"
          role="combobox"
          aria-autocomplete="list"
          aria-expanded={isListOpen}
          aria-controls={LISTBOX_ID}
          aria-activedescendant={
            isListOpen && activeIndex >= 0 ? optionId(activeIndex) : undefined
          }
          type="text"
          placeholder="např. atopická pokožka"
          value={input}
          maxLength={MAX_KEYWORD_LENGTH}
          onChange={(e) => {
            setInput(e.target.value);
            resetList();
          }}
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
      {isListOpen && (
        <ul
          id={LISTBOX_ID}
          role="listbox"
          aria-label="Navržená klíčová slova"
          className="absolute z-10 mt-1 max-h-40 w-full overflow-y-auto rounded-md border border-gray-200 bg-white shadow-lg dark:border-graphite-border dark:bg-graphite-surface"
        >
          {suggestions.map((keyword, index) => (
            <li
              key={keyword}
              id={optionId(index)}
              role="option"
              aria-selected={index === activeIndex}
              // mousedown keeps input focus so the list does not close before the click lands
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => commit(keyword)}
              className={`cursor-pointer px-3 py-1.5 text-sm text-gray-700 hover:bg-gray-50 dark:text-graphite-text dark:hover:bg-white/5 ${
                index === activeIndex ? "bg-gray-100 dark:bg-white/10" : ""
              }`}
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
