import React from "react";
import { render, screen, fireEvent, act } from "@testing-library/react";
import SupplierAutocomplete from "../SupplierAutocomplete";
import { SupplierDto } from "../../../api/generated/api-client";

const mockUseSupplierSearch = jest.fn();
jest.mock("../../../api/hooks/useSuppliers", () => ({
  useSupplierSearch: (searchTerm: string) => mockUseSupplierSearch(searchTerm),
}));

const suppliers = [
  { id: 1, name: "Alpha s.r.o.", code: "ALP", email: "a@alpha.cz" },
  { id: 2, name: "Beta a.s.", code: "BET", phone: "123456789" },
  { id: 3, name: "Gamma", code: "GAM", note: "Preferred" },
] as unknown as SupplierDto[];

const setSearchResult = (result: SupplierDto[], isLoading = false) => {
  mockUseSupplierSearch.mockReturnValue({ suppliers: result, isLoading });
};

const renderComponent = (
  props: Partial<React.ComponentProps<typeof SupplierAutocomplete>> = {},
) => {
  const onSelect = jest.fn();
  const utils = render(
    <div>
      <button type="button">outside</button>
      <SupplierAutocomplete value={null} onSelect={onSelect} {...props} />
    </div>,
  );
  return { ...utils, onSelect, input: screen.getByRole("combobox") };
};

const openWithResults = (input: HTMLElement) => {
  fireEvent.change(input, { target: { value: "al" } });
  return screen.getAllByRole("option");
};

describe("SupplierAutocomplete", () => {
  beforeEach(() => {
    jest.clearAllMocks();
    setSearchResult(suppliers);
  });

  describe("keyboard navigation", () => {
    it("ArrowDown on the input focuses the first option", () => {
      const { input } = renderComponent();
      const options = openWithResults(input);

      fireEvent.keyDown(input, { key: "ArrowDown" });

      expect(options[0]).toHaveFocus();
    });

    it("ArrowDown on the input does nothing when there are no suppliers", () => {
      setSearchResult([]);
      const { input } = renderComponent();
      act(() => input.focus());
      fireEvent.change(input, { target: { value: "zz" } });

      fireEvent.keyDown(input, { key: "ArrowDown" });

      expect(screen.queryAllByRole("option")).toHaveLength(0);
      expect(input).toHaveFocus();
    });

    it("ArrowDown/ArrowUp move focus through options in sequence", () => {
      const { input } = renderComponent();
      const options = openWithResults(input);

      fireEvent.keyDown(input, { key: "ArrowDown" });
      expect(options[0]).toHaveFocus();

      fireEvent.keyDown(options[0], { key: "ArrowDown" });
      expect(options[1]).toHaveFocus();

      fireEvent.keyDown(options[1], { key: "ArrowDown" });
      expect(options[2]).toHaveFocus();

      // ArrowDown on the last option keeps focus where it is
      fireEvent.keyDown(options[2], { key: "ArrowDown" });
      expect(options[2]).toHaveFocus();

      fireEvent.keyDown(options[2], { key: "ArrowUp" });
      expect(options[1]).toHaveFocus();
    });

    it("ArrowUp on the first option returns focus to the input", () => {
      const { input } = renderComponent();
      const options = openWithResults(input);

      fireEvent.keyDown(input, { key: "ArrowDown" });
      expect(options[0]).toHaveFocus();

      fireEvent.keyDown(options[0], { key: "ArrowUp" });

      expect(input).toHaveFocus();
    });

    it.each(["Enter", " "])(
      "pressing %p on an option selects that supplier and closes the dropdown",
      (key) => {
        const { input, onSelect } = renderComponent();
        const options = openWithResults(input);

        fireEvent.keyDown(options[1], { key });

        expect(onSelect).toHaveBeenCalledWith(suppliers[1]);
        expect(input).toHaveValue("Beta a.s.");
        expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
      },
    );

    it("Escape on an option returns focus to the input", () => {
      const { input } = renderComponent();
      const options = openWithResults(input);
      fireEvent.keyDown(input, { key: "ArrowDown" });
      expect(options[0]).toHaveFocus();

      fireEvent.keyDown(options[0], { key: "Escape" });

      // Note: refocusing the input triggers onFocus, which reopens the
      // dropdown, so only the focus handoff is asserted here.
      expect(input).toHaveFocus();
    });

    it("Escape on the input closes the dropdown", () => {
      const { input } = renderComponent();
      openWithResults(input);

      fireEvent.keyDown(input, { key: "Escape" });

      expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
      expect(input).toHaveAttribute("aria-expanded", "false");
    });
  });

  describe("clearing the input", () => {
    it("calls onSelect(null) when the input is cleared while a supplier is selected", () => {
      const { input, onSelect } = renderComponent({ value: suppliers[0] });
      expect(input).toHaveValue("Alpha s.r.o.");

      fireEvent.change(input, { target: { value: "" } });

      expect(onSelect).toHaveBeenCalledTimes(1);
      expect(onSelect).toHaveBeenCalledWith(null);
    });

    it("does not call onSelect when the input is cleared with no selection", () => {
      const { input, onSelect } = renderComponent();
      fireEvent.change(input, { target: { value: "al" } });

      fireEvent.change(input, { target: { value: "" } });

      expect(onSelect).not.toHaveBeenCalled();
    });

    it("does not call onSelect while typing a non-empty value over a selection", () => {
      const { input, onSelect } = renderComponent({ value: suppliers[0] });

      fireEvent.change(input, { target: { value: "Alp" } });

      expect(onSelect).not.toHaveBeenCalled();
    });

    it("resets the input text when the value prop becomes null", () => {
      const { input, rerender, onSelect } = renderComponent({
        value: suppliers[0],
      });
      expect(input).toHaveValue("Alpha s.r.o.");

      rerender(
        <div>
          <button type="button">outside</button>
          <SupplierAutocomplete value={null} onSelect={onSelect} />
        </div>,
      );

      expect(screen.getByRole("combobox")).toHaveValue("");
    });
  });

  describe("click outside", () => {
    it("closes the dropdown on mousedown outside the component", () => {
      const { input } = renderComponent();
      openWithResults(input);
      expect(screen.getByRole("listbox")).toBeInTheDocument();

      fireEvent.mouseDown(screen.getByRole("button", { name: "outside" }));

      expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
      expect(input).toHaveAttribute("aria-expanded", "false");
    });

    it("keeps the dropdown open on mousedown inside the dropdown or input", () => {
      const { input } = renderComponent();
      const options = openWithResults(input);

      fireEvent.mouseDown(options[0]);
      expect(screen.getByRole("listbox")).toBeInTheDocument();

      fireEvent.mouseDown(input);
      expect(screen.getByRole("listbox")).toBeInTheDocument();
    });

    it("removes the document mousedown listener on unmount", () => {
      const removeSpy = jest.spyOn(document, "removeEventListener");
      const { unmount } = renderComponent();

      unmount();

      expect(removeSpy).toHaveBeenCalledWith("mousedown", expect.any(Function));
      removeSpy.mockRestore();
    });
  });

  describe("selection and rendering", () => {
    it("selects a supplier on click", () => {
      const { input, onSelect } = renderComponent();
      const options = openWithResults(input);

      fireEvent.click(options[2]);

      expect(onSelect).toHaveBeenCalledWith(suppliers[2]);
      expect(input).toHaveValue("Gamma");
      expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
    });

    it("renders supplier details (code, email, phone, note)", () => {
      const { input } = renderComponent();
      openWithResults(input);

      expect(screen.getByText("ALP")).toBeInTheDocument();
      expect(screen.getByText("a@alpha.cz")).toBeInTheDocument();
      expect(screen.getByText("123456789")).toBeInTheDocument();
      expect(screen.getByText("Preferred")).toBeInTheDocument();
    });

    it("opens on focus and seeds the search term from the current value", () => {
      const { input } = renderComponent({ value: suppliers[0] });

      fireEvent.focus(input);

      expect(input).toHaveAttribute("aria-expanded", "true");
      expect(screen.getAllByRole("option")).toHaveLength(3);
      expect(mockUseSupplierSearch).toHaveBeenLastCalledWith("Alpha s.r.o.");
    });

    it("shows a loading message while searching", () => {
      setSearchResult([], true);
      const { input } = renderComponent();

      fireEvent.change(input, { target: { value: "al" } });

      expect(screen.getByText("Hledám dodavatele...")).toBeInTheDocument();
    });

    it("shows a no-results message for a search term of 2+ characters", () => {
      setSearchResult([]);
      const { input } = renderComponent();

      fireEvent.change(input, { target: { value: "xyz" } });

      expect(
        screen.getByText('Žádní dodavatelé nenalezeni pro "xyz"'),
      ).toBeInTheDocument();
    });

    it("shows a hint for a search term shorter than 2 characters", () => {
      setSearchResult([]);
      const { input } = renderComponent();

      fireEvent.change(input, { target: { value: "x" } });

      expect(
        screen.getByText("Začněte psát pro vyhledání dodavatelů..."),
      ).toBeInTheDocument();
    });

    it("renders the error message and disabled state", () => {
      const { input } = renderComponent({ error: "Povinné", disabled: true });

      expect(screen.getByText("Povinné")).toBeInTheDocument();
      expect(input).toBeDisabled();
    });
  });
});
