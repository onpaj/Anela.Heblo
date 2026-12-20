import React from "react";
import { render, screen, fireEvent, waitFor } from "@testing-library/react";
import PurchaseOrderForm from "../PurchaseOrderForm";

const mockFetch = jest.fn();
const mockRemoveItem = jest.fn();
let mockPlanningItems: Array<{
  productCode: string;
  productName: string;
  supplier: string;
  addedAt: Date;
}> = [];

jest.mock("../../../api/client", () => ({
  getAuthenticatedApiClient: () => ({
    baseUrl: "http://api.test",
    http: { fetch: (...args: unknown[]) => mockFetch(...args) },
  }),
}));

jest.mock("../../../api/hooks/usePurchaseOrders", () => ({
  useCreatePurchaseOrderMutation: () => ({ mutateAsync: jest.fn() }),
  useUpdatePurchaseOrderMutation: () => ({ mutateAsync: jest.fn() }),
  usePurchaseOrderDetailQuery: () => ({ data: undefined }),
}));

jest.mock("../../../contexts/PurchasePlanningListContext", () => ({
  usePurchasePlanningList: () => ({
    items: mockPlanningItems,
    removeItem: mockRemoveItem,
  }),
}));

jest.mock("../../purchase-orders/form/PurchaseOrderHeader", () => {
  return function MockHeader({ onSupplierSelect }: any) {
    return (
      <div>
        <button
          type="button"
          onClick={() => onSupplierSelect({ id: 1, name: "Firma s.r.o." })}
        >
          select-supplier
        </button>
      </div>
    );
  };
});

jest.mock("../../purchase-orders/form/PurchaseOrderLines", () => {
  return function MockLines({ formData }: any) {
    return (
      <ul>
        {formData.lines.map((line: any, i: number) => (
          <li key={i} data-testid="order-line">
            {`${line.materialId}|${line.materialName}|${line.quantity}|${line.unitPrice}|${line.lineTotal}|${line.selectedMaterial?.productCode ?? ""}`}
          </li>
        ))}
      </ul>
    );
  };
});

const renderForm = () =>
  render(
    <PurchaseOrderForm isOpen onClose={jest.fn()} onSuccess={jest.fn()} />,
  );

const okResponse = (body: unknown) => ({
  ok: true,
  status: 200,
  json: async () => body,
});

describe("PurchaseOrderForm – planning list", () => {
  beforeEach(() => {
    mockFetch.mockReset();
    mockRemoveItem.mockReset();
    mockPlanningItems = [
      { productCode: "MAT-1", productName: "Glycerin", supplier: "Firma, s.r.o.", addedAt: new Date() },
      { productCode: "MAT-2", productName: "Bambucké máslo", supplier: "Jiný dodavatel a.s.", addedAt: new Date() },
      { productCode: "MAT-3", productName: "Vosk", supplier: "Firma s. r. o.", addedAt: new Date() },
    ];
  });

  describe("supplier filtering", () => {
    it("shows all items when no supplier is selected", () => {
      renderForm();
      expect(screen.getByText("(3/3)")).toBeInTheDocument();
      expect(screen.getByText("Glycerin")).toBeInTheDocument();
      expect(screen.getByText("Bambucké máslo")).toBeInTheDocument();
      expect(screen.getByText("Vosk")).toBeInTheDocument();
    });

    it("filters to the selected supplier and toggles back to all", () => {
      renderForm();
      fireEvent.click(screen.getByText("select-supplier"));

      // Spaced "s. r. o." variant is not matched (known normalisation gap).
      expect(screen.getByText("(1/3)")).toBeInTheDocument();
      expect(screen.getByText("Glycerin")).toBeInTheDocument();
      expect(screen.queryByText("Bambucké máslo")).not.toBeInTheDocument();
      expect(screen.queryByText("Vosk")).not.toBeInTheDocument();

      expect(screen.getByText("Pouze Firma s.r.o.")).toBeInTheDocument();
      const toggle = screen
        .getAllByRole("button")
        .find((b) => b.className.includes("rounded-full")) as HTMLElement;
      fireEvent.click(toggle);
      expect(screen.getByText("(3/3)")).toBeInTheDocument();
      expect(screen.getByText("Zobrazit vše")).toBeInTheDocument();
    });

    it("shows the empty-supplier message when nothing matches", () => {
      mockPlanningItems = [mockPlanningItems[1]];
      renderForm();
      fireEvent.click(screen.getByText("select-supplier"));
      expect(
        screen.getByText('Žádné materiály od dodavatele "Firma s.r.o.".'),
      ).toBeInTheDocument();
    });
  });

  describe("handleAddFromPlanningList", () => {
    // Cards render in planning-list order; no supplier is selected here.
    const clickAdd = (productName: string) => {
      const index = mockPlanningItems.findIndex((i) => i.productName === productName);
      fireEvent.click(screen.getAllByRole("button", { name: "Přidat" })[index]);
    };

    it("uses the exact productCode match from the API and its rounded price", async () => {
      mockFetch.mockResolvedValue(
        okResponse({
          materials: [
            { productCode: "MAT-10", productName: "Other", lastPurchasePrice: 99 },
            { productCode: "MAT-1", productName: "Glycerin API", lastPurchasePrice: 12.345678 },
          ],
        }),
      );
      renderForm();
      clickAdd("Glycerin");

      await waitFor(() => expect(mockRemoveItem).toHaveBeenCalledWith("MAT-1"));

      expect(mockFetch).toHaveBeenCalledWith(
        "http://api.test/api/catalog/materials-for-purchase?searchTerm=MAT-1&limit=50",
        { method: "GET" },
      );
      const lines = screen.getAllByTestId("order-line");
      // Empty initial line is replaced rather than appended to.
      expect(lines).toHaveLength(1);
      expect(lines[0]).toHaveTextContent("MAT-1|Glycerin|1|12.3457|12.35|MAT-1");
    });

    it("falls back to a zero-price material when the API has no exact match", async () => {
      mockFetch.mockResolvedValue(
        okResponse({
          materials: [{ productCode: "MAT-10", productName: "Other", lastPurchasePrice: 99 }],
        }),
      );
      renderForm();
      clickAdd("Glycerin");

      await waitFor(() => expect(mockRemoveItem).toHaveBeenCalledWith("MAT-1"));
      const lines = screen.getAllByTestId("order-line");
      expect(lines).toHaveLength(1);
      expect(lines[0]).toHaveTextContent("MAT-1|Glycerin|1|0|0|MAT-1");
    });

    it("falls back to a zero-price material when the response has no materials array", async () => {
      mockFetch.mockResolvedValue(okResponse({}));
      renderForm();
      clickAdd("Glycerin");

      await waitFor(() => expect(mockRemoveItem).toHaveBeenCalledWith("MAT-1"));
      expect(screen.getAllByTestId("order-line")[0]).toHaveTextContent(
        "MAT-1|Glycerin|1|0|0|MAT-1",
      );
    });

    it("takes the catch path on non-ok HTTP status and adds a zero-price line", async () => {
      const consoleSpy = jest.spyOn(console, "error").mockImplementation(() => {});
      mockFetch.mockResolvedValue({ ok: false, status: 500, json: async () => ({}) });
      renderForm();
      clickAdd("Glycerin");

      await waitFor(() => expect(mockRemoveItem).toHaveBeenCalledWith("MAT-1"));
      expect(consoleSpy).toHaveBeenCalledWith(
        "Error fetching material data:",
        expect.objectContaining({ message: "HTTP error! status: 500" }),
      );
      const lines = screen.getAllByTestId("order-line");
      expect(lines).toHaveLength(1);
      // Catch path leaves lineTotal at the default line's 0.
      expect(lines[0]).toHaveTextContent("MAT-1|Glycerin|1|0|0|MAT-1");
      consoleSpy.mockRestore();
    });

    it("takes the catch path when fetch rejects", async () => {
      const consoleSpy = jest.spyOn(console, "error").mockImplementation(() => {});
      mockFetch.mockRejectedValue(new Error("network down"));
      renderForm();
      clickAdd("Glycerin");

      await waitFor(() => expect(mockRemoveItem).toHaveBeenCalledWith("MAT-1"));
      expect(consoleSpy).toHaveBeenCalledWith(
        "Error fetching material data:",
        expect.objectContaining({ message: "network down" }),
      );
      expect(screen.getAllByTestId("order-line")[0]).toHaveTextContent(
        "MAT-1|Glycerin|1|0|0|MAT-1",
      );
      consoleSpy.mockRestore();
    });

    it("appends a new line once the first line already holds a material", async () => {
      mockFetch.mockImplementation(async (url: string) =>
        okResponse({
          materials: url.includes("MAT-1")
            ? [{ productCode: "MAT-1", productName: "Glycerin", lastPurchasePrice: 10 }]
            : [{ productCode: "MAT-2", productName: "Bambucké máslo", lastPurchasePrice: 20 }],
        }),
      );
      renderForm();
      clickAdd("Glycerin");
      await waitFor(() => expect(mockRemoveItem).toHaveBeenCalledWith("MAT-1"));

      clickAdd("Bambucké máslo");
      await waitFor(() => expect(mockRemoveItem).toHaveBeenCalledWith("MAT-2"));

      const lines = screen.getAllByTestId("order-line");
      expect(lines).toHaveLength(2);
      expect(lines[0]).toHaveTextContent("MAT-1|Glycerin|1|10|10|MAT-1");
      expect(lines[1]).toHaveTextContent("MAT-2|Bambucké máslo|1|20|20|MAT-2");
    });
  });
});
