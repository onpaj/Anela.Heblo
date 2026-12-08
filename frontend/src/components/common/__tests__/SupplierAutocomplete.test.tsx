import React from "react";
import { render, screen, fireEvent } from "@testing-library/react";
import SupplierAutocomplete from "../SupplierAutocomplete";
import { SupplierDto } from "../../../api/generated/api-client";

const mockUseSupplierSearch = jest.fn();
jest.mock("../../../api/hooks/useSuppliers", () => ({
  useSupplierSearch: (searchTerm: string) => mockUseSupplierSearch(searchTerm),
}));

const makeSupplier = (id: number, name: string, code: string): SupplierDto =>
  ({ id, name, code } as unknown as SupplierDto);

const suppliers: SupplierDto[] = [
  makeSupplier(1, "Alfa s.r.o.", "ALF"),
  makeSupplier(2, "Beta a.s.", "BET"),
  makeSupplier(3, "Gama spol.", "GAM"),
];

describe("SupplierAutocomplete", () => {
  beforeEach(() => {
    jest.clearAllMocks();
    mockUseSupplierSearch.mockReturnValue({ suppliers, isLoading: false });
  });

  const openDropdown = () => {
    const input = screen.getByRole("combobox");
    fireEvent.focus(input);
    return input;
  };

  it("shows suppliers when the input is focused", () => {
    render(<SupplierAutocomplete value={null} onSelect={jest.fn()} />);

    const input = openDropdown();

    expect(input).toHaveAttribute("aria-expanded", "true");
    expect(screen.getAllByRole("option")).toHaveLength(3);
  });

  it("searches by the selected supplier name when the input is focused", () => {
    render(<SupplierAutocomplete value={suppliers[0]} onSelect={jest.fn()} />);

    openDropdown();

    expect(mockUseSupplierSearch).toHaveBeenLastCalledWith("Alfa s.r.o.");
  });

  describe("keyboard navigation", () => {
    it("ArrowDown on the input focuses the first option", () => {
      render(<SupplierAutocomplete value={null} onSelect={jest.fn()} />);
      const input = openDropdown();

      fireEvent.keyDown(input, { key: "ArrowDown" });

      expect(screen.getAllByRole("option")[0]).toHaveFocus();
    });

    it("ArrowDown on the input does nothing when there are no suppliers", () => {
      mockUseSupplierSearch.mockReturnValue({ suppliers: [], isLoading: false });
      render(<SupplierAutocomplete value={null} onSelect={jest.fn()} />);
      const input = screen.getByRole("combobox");
      input.focus();

      fireEvent.keyDown(input, { key: "ArrowDown" });

      expect(screen.queryAllByRole("option")).toHaveLength(0);
      expect(input).toHaveFocus();
    });

    it("ArrowDown/ArrowUp move focus between options", () => {
      render(<SupplierAutocomplete value={null} onSelect={jest.fn()} />);
      const input = openDropdown();
      fireEvent.keyDown(input, { key: "ArrowDown" });
      const options = screen.getAllByRole("option");

      fireEvent.keyDown(options[0], { key: "ArrowDown" });
      expect(options[1]).toHaveFocus();

      fireEvent.keyDown(options[1], { key: "ArrowDown" });
      expect(options[2]).toHaveFocus();

      // ArrowDown past the last option keeps focus on the last option
      fireEvent.keyDown(options[2], { key: "ArrowDown" });
      expect(options[2]).toHaveFocus();

      fireEvent.keyDown(options[2], { key: "ArrowUp" });
      expect(options[1]).toHaveFocus();
    });

    it("ArrowUp on the first option returns focus to the input", () => {
      render(<SupplierAutocomplete value={null} onSelect={jest.fn()} />);
      const input = openDropdown();
      fireEvent.keyDown(input, { key: "ArrowDown" });
      const firstOption = screen.getAllByRole("option")[0];
      expect(firstOption).toHaveFocus();

      fireEvent.keyDown(firstOption, { key: "ArrowUp" });

      expect(input).toHaveFocus();
    });

    it.each(["Enter", " "])(
      "pressing %p on an option selects that supplier and closes the dropdown",
      (key) => {
        const onSelect = jest.fn();
        render(<SupplierAutocomplete value={null} onSelect={onSelect} />);
        const input = openDropdown();
        fireEvent.keyDown(input, { key: "ArrowDown" });
        const options = screen.getAllByRole("option");
        fireEvent.keyDown(options[0], { key: "ArrowDown" });

        fireEvent.keyDown(options[1], { key });

        expect(onSelect).toHaveBeenCalledWith(suppliers[1]);
        expect(input).toHaveValue("Beta a.s.");
        expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
      },
    );

    it("Escape on an option returns focus to the input", () => {
      render(<SupplierAutocomplete value={null} onSelect={jest.fn()} />);
      const input = openDropdown();
      fireEvent.keyDown(input, { key: "ArrowDown" });

      fireEvent.keyDown(screen.getAllByRole("option")[0], { key: "Escape" });

      // Note: refocusing the input triggers its onFocus handler, which
      // re-opens the dropdown, so only the focus move is asserted here.
      expect(input).toHaveFocus();
    });

    it("Escape on the input closes the dropdown", () => {
      render(<SupplierAutocomplete value={null} onSelect={jest.fn()} />);
      const input = openDropdown();
      expect(screen.getByRole("listbox")).toBeInTheDocument();

      fireEvent.keyDown(input, { key: "Escape" });

      expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
      expect(input).toHaveAttribute("aria-expanded", "false");
    });
  });

  describe("clearing the input", () => {
    it("calls onSelect(null) when the input is cleared while a supplier is selected", () => {
      const onSelect = jest.fn();
      render(<SupplierAutocomplete value={suppliers[0]} onSelect={onSelect} />);
      const input = screen.getByRole("combobox");
      expect(input).toHaveValue("Alfa s.r.o.");

      fireEvent.change(input, { target: { value: "" } });

      expect(onSelect).toHaveBeenCalledTimes(1);
      expect(onSelect).toHaveBeenCalledWith(null);
    });

    it("does not call onSelect when the input is cleared with no selection", () => {
      const onSelect = jest.fn();
      render(<SupplierAutocomplete value={null} onSelect={onSelect} />);
      const input = screen.getByRole("combobox");

      fireEvent.change(input, { target: { value: "Al" } });
      fireEvent.change(input, { target: { value: "" } });

      expect(onSelect).not.toHaveBeenCalled();
    });

    it("does not call onSelect while typing a non-empty value", () => {
      const onSelect = jest.fn();
      render(<SupplierAutocomplete value={suppliers[0]} onSelect={onSelect} />);

      fireEvent.change(screen.getByRole("combobox"), {
        target: { value: "Alf" },
      });

      expect(onSelect).not.toHaveBeenCalled();
    });
  });

  describe("click outside", () => {
    it("closes the dropdown on mousedown outside the component", () => {
      render(
        <div>
          <button type="button">outside</button>
          <SupplierAutocomplete value={null} onSelect={jest.fn()} />
        </div>,
      );
      openDropdown();
      expect(screen.getByRole("listbox")).toBeInTheDocument();

      fireEvent.mouseDown(screen.getByRole("button", { name: "outside" }));

      expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
    });

    it("keeps the dropdown open on mousedown inside the dropdown or input", () => {
      render(<SupplierAutocomplete value={null} onSelect={jest.fn()} />);
      const input = openDropdown();

      fireEvent.mouseDown(screen.getAllByRole("option")[0]);
      expect(screen.getByRole("listbox")).toBeInTheDocument();

      fireEvent.mouseDown(input);
      expect(screen.getByRole("listbox")).toBeInTheDocument();
    });

    it("removes the document mousedown listener on unmount", () => {
      const removeSpy = jest.spyOn(document, "removeEventListener");
      const { unmount } = render(
        <SupplierAutocomplete value={null} onSelect={jest.fn()} />,
      );

      unmount();

      expect(removeSpy).toHaveBeenCalledWith("mousedown", expect.any(Function));
      removeSpy.mockRestore();
    });
  });

  it("selects a supplier on click", () => {
    const onSelect = jest.fn();
    render(<SupplierAutocomplete value={null} onSelect={onSelect} />);
    const input = openDropdown();

    fireEvent.click(screen.getAllByRole("option")[2]);

    expect(onSelect).toHaveBeenCalledWith(suppliers[2]);
    expect(input).toHaveValue("Gama spol.");
    expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
  });
});
