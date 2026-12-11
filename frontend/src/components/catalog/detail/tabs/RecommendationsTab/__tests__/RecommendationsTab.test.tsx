import React from "react";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import RecommendationsTab from "../RecommendationsTab";
import {
  useProductRecommendations,
  useCreateProductRecommendation,
  useUpdateProductRecommendation,
  useDeleteProductRecommendation,
  useRecommendationKeywords,
} from "../../../../../../api/hooks/useProductRecommendations";
import { SwaggerException } from "../../../../../../api/generated/api-client";
import { usePermissionsContext } from "../../../../../../auth/PermissionsContext";

jest.mock("../../../../../../api/hooks/useProductRecommendations", () => ({
  useProductRecommendations: jest.fn(),
  useCreateProductRecommendation: jest.fn(),
  useUpdateProductRecommendation: jest.fn(),
  useDeleteProductRecommendation: jest.fn(),
  useRecommendationKeywords: jest.fn(),
}));
jest.mock("../../../../../../auth/PermissionsContext", () => ({
  usePermissionsContext: jest.fn(),
}));

const items = [
  {
    id: 1,
    productKey: "ABC",
    text: "Doporučit k suché pleti",
    keywords: ["suchá pleť", "krém"],
    createdAt: new Date(2026, 0, 5),
    createdByUsername: "Jana",
  },
  {
    id: 2,
    productKey: "ABC",
    text: "Druhé",
    keywords: [],
    createdAt: new Date(2026, 0, 6),
    createdByUsername: "Petr",
    modifiedAt: new Date(2026, 1, 7),
    modifiedByUsername: "Eva",
  },
];

const swaggerError = (status: number, errorCode: string) =>
  new SwaggerException(
    "error",
    status,
    JSON.stringify({ success: false, errorCode }),
    {},
    null,
  );

const mutate = { mutateAsync: jest.fn(), isPending: false };
const updateMutate = { mutateAsync: jest.fn(), isPending: false };

const setup = (
  opts: { canWrite?: boolean; data?: any[]; isPending?: boolean; error?: unknown } = {},
) => {
  const { canWrite = true, data = items, isPending = false, error = null } = opts;
  mutate.isPending = isPending;
  (usePermissionsContext as jest.Mock).mockReturnValue({
    hasPermission: (p: string) =>
      p === "customer.product_recommendations.read" ||
      (canWrite && p === "customer.product_recommendations.write"),
  });
  (useProductRecommendations as jest.Mock).mockReturnValue({
    data: { productKey: "ABC", items: data },
    isLoading: false,
    error,
  });
  (useCreateProductRecommendation as jest.Mock).mockReturnValue(mutate);
  (useUpdateProductRecommendation as jest.Mock).mockReturnValue(updateMutate);
  (useDeleteProductRecommendation as jest.Mock).mockReturnValue(mutate);
  (useRecommendationKeywords as jest.Mock).mockReturnValue({ data: { keywords: [] } });
  return render(<RecommendationsTab productCode="ABC001" />);
};

describe("RecommendationsTab", () => {
  beforeEach(() => {
    mutate.mutateAsync = jest.fn().mockResolvedValue({});
    updateMutate.mutateAsync = jest.fn().mockResolvedValue({});
  });

  it("edit prefills the form and calls update with the id, not create", async () => {
    setup();
    await userEvent.click(screen.getAllByRole("button", { name: "Upravit doporučení" })[0]);
    expect(screen.getByText("Upravit doporučení", { selector: "h3" })).toBeInTheDocument();
    expect(screen.getByLabelText("Doporučení")).toHaveValue("Doporučit k suché pleti");
    expect(screen.getByRole("button", { name: "Odebrat krém" })).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Uložit" }));
    expect(updateMutate.mutateAsync).toHaveBeenCalledWith({
      id: 1,
      text: "Doporučit k suché pleti",
      keywords: ["suchá pleť", "krém"],
    });
    expect(mutate.mutateAsync).not.toHaveBeenCalled();
  });

  it("names the dialog by its heading", async () => {
    setup();
    await userEvent.click(screen.getByRole("button", { name: "Přidat doporučení" }));
    expect(screen.getByRole("dialog", { name: "Nové doporučení" })).toBeInTheDocument();
  });

  it("shows Czech fallback when save fails without an error envelope", async () => {
    setup();
    mutate.mutateAsync = jest
      .fn()
      .mockRejectedValue(
        new SwaggerException("An unexpected server error occurred.", 500, "", {}, null),
      );
    await userEvent.click(screen.getByRole("button", { name: "Přidat doporučení" }));
    await userEvent.type(screen.getByLabelText("Doporučení"), "Text");
    await userEvent.click(screen.getByRole("button", { name: "Uložit" }));
    await waitFor(() =>
      expect(screen.getByRole("alert")).toHaveTextContent("Doporučení se nepodařilo uložit."),
    );
  });

  it("shows Czech fallback when delete fails without an error envelope", async () => {
    setup();
    mutate.mutateAsync = jest
      .fn()
      .mockRejectedValue(new SwaggerException("Forbidden", 403, "", {}, null));
    await userEvent.click(screen.getAllByRole("button", { name: "Smazat doporučení" })[0]);
    await userEvent.click(screen.getByRole("button", { name: "Smazat" }));
    await waitFor(() =>
      expect(screen.getByRole("alert")).toHaveTextContent("Doporučení se nepodařilo smazat."),
    );
  });

  it("shows load error with Czech fallback", () => {
    setup({ error: new SwaggerException("An unexpected server error occurred.", 500, "", {}, null) });
    expect(
      screen.getByText("Chyba při načítání doporučení: neznámá chyba"),
    ).toBeInTheDocument();
  });

  it("Escape with the suggestion list open keeps the modal open", async () => {
    setup();
    (useRecommendationKeywords as jest.Mock).mockReturnValue({ data: { keywords: ["olej"] } });
    await userEvent.click(screen.getByRole("button", { name: "Přidat doporučení" }));
    await userEvent.click(screen.getByLabelText("Klíčová slova"));
    expect(screen.getByRole("listbox")).toBeInTheDocument();
    await userEvent.keyboard("{Escape}");
    expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
    expect(screen.getByText("Nové doporučení")).toBeInTheDocument();
  });

  it("shows records with keywords and author", () => {
    setup();
    expect(screen.getByText("Doporučení pro rodinu ABC (2)")).toBeInTheDocument();
    expect(screen.getByText("suchá pleť")).toBeInTheDocument();
    expect(screen.getByText(/Přidal\(a\) Jana 5\. 1\. 2026/)).toBeInTheDocument();
    expect(screen.getAllByText(/Upraveno/)).toHaveLength(1);
    expect(screen.getByText(/Upraveno Eva 7\. 2\. 2026/)).toBeInTheDocument();
  });

  it("shows empty state", () => {
    setup({ data: [] });
    expect(
      screen.getByText("Zatím žádná doporučení pro tuto produktovou rodinu."),
    ).toBeInTheDocument();
  });

  it("hides actions without write permission", () => {
    setup({ canWrite: false });
    expect(screen.queryByText("Přidat doporučení")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Upravit doporučení" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Smazat doporučení" })).not.toBeInTheDocument();
  });

  it("delete asks inline then calls mutation with id", async () => {
    setup();
    await userEvent.click(screen.getAllByRole("button", { name: "Smazat doporučení" })[0]);
    expect(screen.getByText("Opravdu smazat?")).toBeInTheDocument();
    expect(mutate.mutateAsync).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole("button", { name: "Smazat" }));
    expect(mutate.mutateAsync).toHaveBeenCalledWith(1);
  });

  it("shows translated error when save fails and keeps modal open", async () => {
    setup();
    mutate.mutateAsync = jest
      .fn()
      .mockRejectedValue(swaggerError(400, "ProductRecommendationInvalidText"));
    await userEvent.click(screen.getByRole("button", { name: "Přidat doporučení" }));
    await userEvent.type(screen.getByLabelText("Doporučení"), "Text");
    await userEvent.click(screen.getByRole("button", { name: "Uložit" }));
    await waitFor(() =>
      expect(screen.getByRole("alert")).toHaveTextContent(
        "Text doporučení je povinný a může mít nejvýše 4000 znaků.",
      ),
    );
    expect(screen.getByText("Nové doporučení")).toBeInTheDocument();
  });

  it("shows translated error when delete fails because record is gone", async () => {
    setup();
    mutate.mutateAsync = jest
      .fn()
      .mockRejectedValue(swaggerError(404, "ProductRecommendationNotFound"));
    await userEvent.click(screen.getAllByRole("button", { name: "Smazat doporučení" })[0]);
    await userEvent.click(screen.getByRole("button", { name: "Smazat" }));
    await waitFor(() =>
      expect(screen.getByRole("alert")).toHaveTextContent(
        "Doporučení nebylo nalezeno (možná ho mezitím někdo smazal).",
      ),
    );
    expect(screen.queryByText("Opravdu smazat?")).not.toBeInTheDocument();
  });

  it("includes uncommitted typed keyword when saving", async () => {
    setup();
    await userEvent.click(screen.getByRole("button", { name: "Přidat doporučení" }));
    await userEvent.type(screen.getByLabelText("Doporučení"), "Text");
    await userEvent.type(screen.getByLabelText("Klíčová slova"), "alergie");
    await userEvent.click(screen.getByRole("button", { name: "Uložit" }));
    expect(mutate.mutateAsync).toHaveBeenCalledWith({
      productCode: "ABC001",
      text: "Text",
      keywords: ["alergie"],
    });
  });

  it("ignores Escape while save is pending", async () => {
    setup({ isPending: true });
    await userEvent.click(screen.getByRole("button", { name: "Přidat doporučení" }));
    await userEvent.keyboard("{Escape}");
    expect(screen.getByText("Nové doporučení")).toBeInTheDocument();
  });

  it("closes on Escape when idle", async () => {
    setup();
    await userEvent.click(screen.getByRole("button", { name: "Přidat doporučení" }));
    await userEvent.keyboard("{Escape}");
    expect(screen.queryByText("Nové doporučení")).not.toBeInTheDocument();
  });

  it("falls back to unknown user when usernames are missing", () => {
    setup({
      data: [
        {
          id: 3,
          productKey: "ABC",
          text: "X",
          keywords: [],
          createdAt: new Date(2026, 0, 5),
          createdByUsername: null,
          modifiedAt: new Date(2026, 1, 7),
          modifiedByUsername: null,
        },
      ],
    });
    expect(screen.getByText(/Přidal\(a\) neznámý uživatel 5\. 1\. 2026/)).toBeInTheDocument();
    expect(screen.getByText(/Upraveno neznámý uživatel 7\. 2\. 2026/)).toBeInTheDocument();
  });

  it("disables save while text is blank", async () => {
    setup();
    await userEvent.click(screen.getByRole("button", { name: "Přidat doporučení" }));
    expect(screen.getByRole("button", { name: "Uložit" })).toBeDisabled();
  });
});
