import React, { useState } from "react";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import KeywordChipInput from "../KeywordChipInput";
import { useRecommendationKeywords } from "../../../../../../api/hooks/useProductRecommendations";

jest.mock("../../../../../../api/hooks/useProductRecommendations", () => ({
  useRecommendationKeywords: jest.fn(),
}));

const Harness: React.FC<{ initial?: string[]; onChangeSpy?: (v: string[]) => void }> = ({
  initial = [],
  onChangeSpy,
}) => {
  const [value, setValue] = useState<string[]>(initial);
  return (
    <KeywordChipInput
      value={value}
      onChange={(next) => {
        onChangeSpy?.(next);
        setValue(next);
      }}
    />
  );
};

const input = () => screen.getByLabelText("Klíčová slova");

describe("KeywordChipInput", () => {
  beforeEach(() => {
    (useRecommendationKeywords as jest.Mock).mockReturnValue({
      data: { keywords: ["suchá pleť", "Krém"] },
    });
  });

  it("shows the tag-style placeholder", () => {
    render(<Harness />);
    expect(screen.getByPlaceholderText("např. atopická pokožka")).toBeInTheDocument();
  });

  it("adds trimmed keyword on Enter", async () => {
    render(<Harness />);
    await userEvent.type(input(), "  mastná pleť  {enter}");
    expect(screen.getByText("mastná pleť")).toBeInTheDocument();
  });

  it("ignores case-insensitive duplicate", async () => {
    const spy = jest.fn();
    render(<Harness initial={["Krém"]} onChangeSpy={spy} />);
    await userEvent.type(input(), "krém{enter}");
    expect(spy).not.toHaveBeenCalled();
  });

  it("adds on comma", async () => {
    render(<Harness />);
    await userEvent.type(input(), "olej,");
    expect(screen.getByText("olej")).toBeInTheDocument();
  });

  it("removes on ×", async () => {
    render(<Harness initial={["olej"]} />);
    await userEvent.click(screen.getByRole("button", { name: "Odebrat olej" }));
    expect(screen.queryByText("olej")).not.toBeInTheDocument();
  });

  it("backspace on empty input removes last", async () => {
    render(<Harness initial={["a", "b"]} />);
    await userEvent.type(input(), "{backspace}");
    expect(screen.queryByText("b")).not.toBeInTheDocument();
    expect(screen.getByText("a")).toBeInTheDocument();
  });

  it("refuses a 21st keyword at 20", async () => {
    const initial = Array.from({ length: 20 }, (_, i) => `k${i}`);
    const spy = jest.fn();
    render(<Harness initial={initial} onChangeSpy={spy} />);
    await userEvent.type(input(), "další{enter}");
    expect(spy).not.toHaveBeenCalled();
    expect(screen.queryByText("další")).not.toBeInTheDocument();
    expect(screen.getByText("20/20")).toBeInTheDocument();
  });

  it("backspace at 20 removes the last chip", async () => {
    const initial = Array.from({ length: 20 }, (_, i) => `k${i}`);
    render(<Harness initial={initial} />);
    await userEvent.type(input(), "{backspace}");
    expect(screen.queryByText("k19")).not.toBeInTheDocument();
    expect(screen.getByText("k18")).toBeInTheDocument();
  });

  it("commits pending text on blur", async () => {
    render(<Harness />);
    await userEvent.type(input(), "alergie");
    await userEvent.tab();
    expect(screen.getByText("alergie")).toBeInTheDocument();
  });

  it("does not double-add when a suggestion is clicked", async () => {
    const spy = jest.fn();
    render(<Harness onChangeSpy={spy} />);
    await userEvent.click(input());
    await userEvent.click(screen.getByRole("option", { name: "suchá pleť" }));
    expect(spy).toHaveBeenCalledTimes(1);
  });

  it("exposes the input as a combobox tied to the suggestion list", async () => {
    render(<Harness />);
    expect(input()).toHaveAttribute("role", "combobox");
    expect(input()).toHaveAttribute("aria-expanded", "false");
    await userEvent.click(input());
    expect(input()).toHaveAttribute("aria-expanded", "true");
    expect(input()).toHaveAttribute("aria-controls", screen.getByRole("listbox").id);
  });

  it("ArrowDown then Enter picks the highlighted suggestion instead of typed text", async () => {
    const spy = jest.fn();
    render(<Harness onChangeSpy={spy} />);
    await userEvent.type(input(), "suc{arrowdown}");
    expect(screen.getByRole("option", { name: "suchá pleť" })).toHaveAttribute(
      "aria-selected",
      "true",
    );
    await userEvent.keyboard("{enter}");
    expect(spy).toHaveBeenCalledWith(["suchá pleť"]);
  });

  it("Escape closes the suggestion list without reaching document listeners", async () => {
    const documentListener = jest.fn();
    document.addEventListener("keydown", documentListener);
    render(<Harness />);
    await userEvent.click(input());
    await userEvent.keyboard("{Escape}");
    expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
    expect(documentListener.mock.calls.some(([e]) => !e.defaultPrevented)).toBe(false);
    document.removeEventListener("keydown", documentListener);
  });

  it("keeps typed text when the list is full", async () => {
    const initial = Array.from({ length: 20 }, (_, i) => `k${i}`);
    render(<Harness initial={initial} />);
    await userEvent.type(input(), "další{enter}");
    expect(input()).toHaveValue("další");
  });

  it("suggests keywords excluding chosen and adds on click", async () => {
    render(<Harness initial={["krém"]} />);
    await userEvent.click(input());
    expect(screen.queryByRole("option", { name: "Krém" })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("option", { name: "suchá pleť" }));
    expect(screen.getByText("suchá pleť")).toBeInTheDocument();
  });
});
