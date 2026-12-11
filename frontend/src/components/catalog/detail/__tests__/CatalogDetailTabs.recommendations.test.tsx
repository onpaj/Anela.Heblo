import React from "react";
import { render, screen } from "@testing-library/react";
import CatalogDetailTabs from "../CatalogDetailTabs";
import { ProductType } from "../../../../api/hooks/useCatalog";
import { usePermissionsContext } from "../../../../auth/PermissionsContext";

jest.mock("../../../../auth/PermissionsContext", () => ({
  usePermissionsContext: jest.fn(),
}));
jest.mock("../tabs/BasicInfoTab/BasicInfoTab", () => () => <div />);
jest.mock("../tabs/PurchaseHistoryTab", () => () => <div />);
jest.mock("../tabs/MarginsTab/MarginsTab", () => () => <div />);
jest.mock("../tabs/JournalTab", () => () => <div />);
jest.mock("../tabs/UsageTab", () => () => <div />);
jest.mock("../tabs/CompositionTab", () => () => <div />);
jest.mock("../tabs/MaterialDocumentsTab", () => () => <div />);
jest.mock("../tabs/PifDocumentsTab", () => () => <div />);
jest.mock("../tabs/RecommendationsTab/RecommendationsTab", () => () => <div />);

const renderTabs = (type: ProductType, canRead: boolean) => {
  (usePermissionsContext as jest.Mock).mockReturnValue({
    hasPermission: (p: string) =>
      canRead && p === "customer.product_recommendations.read",
  });
  render(
    <CatalogDetailTabs
      item={{ productCode: "X", type } as any}
      activeTab="basic"
      onTabChange={jest.fn()}
      detailData={undefined}
      isLoading={false}
      journalEntries={[]}
      onManufactureDifficultyClick={jest.fn()}
      onAddJournalEntry={jest.fn()}
      onEditJournalEntry={jest.fn()}
      onViewAllEntries={jest.fn()}
    />,
  );
};

describe("CatalogDetailTabs recommendations tab", () => {
  it.each([ProductType.Product, ProductType.Goods])(
    "shows Doporučení tab for %s with read permission",
    (type) => {
      renderTabs(type, true);
      expect(screen.getByText("Doporučení")).toBeInTheDocument();
    },
  );

  it("hides it for Material", () => {
    renderTabs(ProductType.Material, true);
    expect(screen.queryByText("Doporučení")).not.toBeInTheDocument();
  });

  it("hides it without permission", () => {
    renderTabs(ProductType.Product, false);
    expect(screen.queryByText("Doporučení")).not.toBeInTheDocument();
  });
});
