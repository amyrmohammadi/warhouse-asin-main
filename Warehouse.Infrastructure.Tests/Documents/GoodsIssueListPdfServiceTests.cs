using ClosedXML.Excel;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Enums;
using Warehouse.Infrastructure.Documents;
using Xunit;

namespace Warehouse.Infrastructure.Tests.Documents;

public sealed class GoodsIssueListPdfServiceTests
{
    [Fact]
    public async Task Items_PrintsAllRowsAndSelectedColumns_WithPersianValuesAndRepeatingHeaders()
    {
        var converter = new Converter();
        await new GoodsIssueListPdfService(converter).GenerateItemsAsync(
            Enumerable.Range(1, 201).Select(index => new GoodsIssueItemRowSummary
            {
                ProductTitle = "کالا " + index, Quantity = 1234.5m, AssetNumber = "HIDDEN",
                ExitReason = GoodsIssueExitReason.Repair, IsReturnable = true,
                ReturnAtUtc = new DateTimeOffset(2026, 11, 3, 0, 0, 0, TimeSpan.Zero)
            }).ToArray(), ["productTitle", "quantity", "id", "exitReason", "isReturnable", "returnAtUtc"]);
        using var workbook = new XLWorkbook(new MemoryStream(converter.Workbook!));
        var sheet = workbook.Worksheet(1);
        Assert.Equal("گزارش خروج کالا", sheet.Cell(1, 1).GetString());
        Assert.Equal("کالا 201", sheet.Cell(203, 1).GetString());
        Assert.Equal("1,234.5", sheet.Cell(3, 2).GetString());
        Assert.Equal("201", sheet.Cell(203, 3).GetString());
        Assert.Equal("تعمیر", sheet.Cell(3, 4).GetString());
        Assert.Equal("دارد", sheet.Cell(3, 5).GetString());
        Assert.Equal("1405/08/12", sheet.Cell(3, 6).GetString());
        Assert.Equal(6, sheet.LastColumnUsed()!.ColumnNumber());
        Assert.DoesNotContain(sheet.CellsUsed(), cell => cell.GetString().Contains("HIDDEN"));
        Assert.True(sheet.RightToLeft);
        Assert.Equal(1, sheet.PageSetup.PagesWide);
        Assert.Equal(0, sheet.PageSetup.PagesTall);
        Assert.Equal(2, sheet.PageSetup.LastRowToRepeatAtTop);
        await ExcelInputValidator.ValidateAsync(converter.Workbook!, new LibreOfficeOptions(), default);
    }

    [Fact]
    public async Task Issues_PrintsDocumentColumns_WithoutInterpretingFormulas()
    {
        var converter = new Converter();
        await new GoodsIssueListPdfService(converter).GenerateIssuesAsync([
            new GoodsIssueSummary { IssueNumber = "=1+2", Description = "شرح", Items = [new(), new()] }
        ], ["issueNumber", "itemCount", "description"]);
        using var workbook = new XLWorkbook(new MemoryStream(converter.Workbook!));
        var sheet = workbook.Worksheet(1);
        Assert.Equal("=1+2", sheet.Cell(3, 1).GetString());
        Assert.False(sheet.Cell(3, 1).HasFormula);
        Assert.Equal("2", sheet.Cell(3, 2).GetString());
        Assert.Equal("شرح", sheet.Cell(3, 3).GetString());
    }

    private sealed class Converter : IExcelToPdfService
    {
        public byte[]? Workbook { get; private set; }
        public Task<byte[]> ConvertAsync(byte[] excelBytes, CancellationToken cancellationToken = default)
        {
            Workbook = excelBytes;
            return Task.FromResult(new byte[] { 1 });
        }
    }
}
