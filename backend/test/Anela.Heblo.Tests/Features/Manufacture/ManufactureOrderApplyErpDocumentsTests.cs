using Anela.Heblo.Domain.Features.Manufacture;
using Xunit;

namespace Anela.Heblo.Tests.Features.Manufacture;

public class ManufactureOrderApplyErpDocumentsTests
{
    private static readonly DateTime Stamp = new(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Earlier = new(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);

    private static ManufactureOrder CreateOrderWithExistingDocs() => new()
    {
        ErpOrderNumberSemiproduct = "OLD-SP",
        ErpOrderNumberSemiproductDate = Earlier,
        ErpOrderNumberProduct = "OLD-P",
        ErpOrderNumberProductDate = Earlier,
        DocMaterialIssueForSemiProduct = "OLD-1",
        DocMaterialIssueForSemiProductDate = Earlier,
        DocSemiProductReceipt = "OLD-2",
        DocSemiProductReceiptDate = Earlier,
        DocSemiProductIssueForProduct = "OLD-3",
        DocSemiProductIssueForProductDate = Earlier,
        DocMaterialIssueForProduct = "OLD-4",
        DocMaterialIssueForProductDate = Earlier,
        DocProductReceipt = "OLD-5",
        DocProductReceiptDate = Earlier,
    };

    [Fact]
    public void ApplyErpDocuments_AllProvided_SetsEveryCodeAndDate()
    {
        var order = new ManufactureOrder();

        order.ApplyErpDocuments(Stamp, "SP", "P", "D1", "D2", "D3", "D4", "D5");

        Assert.Equal("SP", order.ErpOrderNumberSemiproduct);
        Assert.Equal(Stamp, order.ErpOrderNumberSemiproductDate);
        Assert.Equal("P", order.ErpOrderNumberProduct);
        Assert.Equal(Stamp, order.ErpOrderNumberProductDate);
        Assert.Equal("D1", order.DocMaterialIssueForSemiProduct);
        Assert.Equal(Stamp, order.DocMaterialIssueForSemiProductDate);
        Assert.Equal("D2", order.DocSemiProductReceipt);
        Assert.Equal(Stamp, order.DocSemiProductReceiptDate);
        Assert.Equal("D3", order.DocSemiProductIssueForProduct);
        Assert.Equal(Stamp, order.DocSemiProductIssueForProductDate);
        Assert.Equal("D4", order.DocMaterialIssueForProduct);
        Assert.Equal(Stamp, order.DocMaterialIssueForProductDate);
        Assert.Equal("D5", order.DocProductReceipt);
        Assert.Equal(Stamp, order.DocProductReceiptDate);
    }

    [Fact]
    public void ApplyErpDocuments_NothingProvided_LeavesEverythingUntouched()
    {
        var order = CreateOrderWithExistingDocs();

        order.ApplyErpDocuments(Stamp);

        Assert.Equal("OLD-SP", order.ErpOrderNumberSemiproduct);
        Assert.Equal(Earlier, order.ErpOrderNumberSemiproductDate);
        Assert.Equal("OLD-P", order.ErpOrderNumberProduct);
        Assert.Equal(Earlier, order.ErpOrderNumberProductDate);
        Assert.Equal("OLD-1", order.DocMaterialIssueForSemiProduct);
        Assert.Equal(Earlier, order.DocMaterialIssueForSemiProductDate);
        Assert.Equal("OLD-2", order.DocSemiProductReceipt);
        Assert.Equal(Earlier, order.DocSemiProductReceiptDate);
        Assert.Equal("OLD-3", order.DocSemiProductIssueForProduct);
        Assert.Equal(Earlier, order.DocSemiProductIssueForProductDate);
        Assert.Equal("OLD-4", order.DocMaterialIssueForProduct);
        Assert.Equal(Earlier, order.DocMaterialIssueForProductDate);
        Assert.Equal("OLD-5", order.DocProductReceipt);
        Assert.Equal(Earlier, order.DocProductReceiptDate);
    }

    [Fact]
    public void ApplyErpDocuments_NothingProvided_OnFreshOrder_KeepsFieldsNull()
    {
        var order = new ManufactureOrder();

        order.ApplyErpDocuments(Stamp);

        Assert.Null(order.ErpOrderNumberSemiproduct);
        Assert.Null(order.ErpOrderNumberSemiproductDate);
        Assert.Null(order.DocProductReceipt);
        Assert.Null(order.DocProductReceiptDate);
    }

    [Fact]
    public void ApplyErpDocuments_OnlySemiproductOrderNumber_StampsOnlyThatPair()
    {
        var order = CreateOrderWithExistingDocs();

        order.ApplyErpDocuments(Stamp, erpOrderNumberSemiproduct: "SP");

        Assert.Equal("SP", order.ErpOrderNumberSemiproduct);
        Assert.Equal(Stamp, order.ErpOrderNumberSemiproductDate);
        Assert.Equal("OLD-P", order.ErpOrderNumberProduct);
        Assert.Equal(Earlier, order.ErpOrderNumberProductDate);
        Assert.Equal(Earlier, order.DocProductReceiptDate);
    }

    [Fact]
    public void ApplyErpDocuments_OnlyProductOrderNumber_StampsOnlyThatPair()
    {
        var order = CreateOrderWithExistingDocs();

        order.ApplyErpDocuments(Stamp, erpOrderNumberProduct: "P");

        Assert.Equal("P", order.ErpOrderNumberProduct);
        Assert.Equal(Stamp, order.ErpOrderNumberProductDate);
        Assert.Equal("OLD-SP", order.ErpOrderNumberSemiproduct);
        Assert.Equal(Earlier, order.ErpOrderNumberSemiproductDate);
    }

    [Fact]
    public void ApplyErpDocuments_OnlyMaterialIssueForSemiProduct_StampsOnlyThatPair()
    {
        var order = CreateOrderWithExistingDocs();
        order.ApplyErpDocuments(Stamp, docMaterialIssueForSemiProduct: "D1");
        Assert.Equal("D1", order.DocMaterialIssueForSemiProduct);
        Assert.Equal(Stamp, order.DocMaterialIssueForSemiProductDate);
        Assert.Equal(Earlier, order.DocSemiProductReceiptDate);
    }

    [Fact]
    public void ApplyErpDocuments_OnlySemiProductReceipt_StampsOnlyThatPair()
    {
        var order = CreateOrderWithExistingDocs();
        order.ApplyErpDocuments(Stamp, docSemiProductReceipt: "D2");
        Assert.Equal("D2", order.DocSemiProductReceipt);
        Assert.Equal(Stamp, order.DocSemiProductReceiptDate);
        Assert.Equal(Earlier, order.DocMaterialIssueForSemiProductDate);
    }

    [Fact]
    public void ApplyErpDocuments_OnlySemiProductIssueForProduct_StampsOnlyThatPair()
    {
        var order = CreateOrderWithExistingDocs();
        order.ApplyErpDocuments(Stamp, docSemiProductIssueForProduct: "D3");
        Assert.Equal("D3", order.DocSemiProductIssueForProduct);
        Assert.Equal(Stamp, order.DocSemiProductIssueForProductDate);
        Assert.Equal(Earlier, order.DocMaterialIssueForProductDate);
    }

    [Fact]
    public void ApplyErpDocuments_OnlyMaterialIssueForProduct_StampsOnlyThatPair()
    {
        var order = CreateOrderWithExistingDocs();
        order.ApplyErpDocuments(Stamp, docMaterialIssueForProduct: "D4");
        Assert.Equal("D4", order.DocMaterialIssueForProduct);
        Assert.Equal(Stamp, order.DocMaterialIssueForProductDate);
        Assert.Equal(Earlier, order.DocSemiProductIssueForProductDate);
    }

    [Fact]
    public void ApplyErpDocuments_OnlyProductReceipt_StampsOnlyThatPair()
    {
        var order = CreateOrderWithExistingDocs();
        order.ApplyErpDocuments(Stamp, docProductReceipt: "D5");
        Assert.Equal("D5", order.DocProductReceipt);
        Assert.Equal(Stamp, order.DocProductReceiptDate);
        Assert.Equal(Earlier, order.ErpOrderNumberProductDate);
    }
}
