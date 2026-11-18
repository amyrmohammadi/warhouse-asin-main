using System.Reflection;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Warehouse.Application.Common.Authorization;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Application.Features.Inventory.GoodsIssues.Queries.GetGoodsIssueById;
using Warehouse.Application.Features.Inventory.GoodsIssues.Queries.GetGoodsIssueItems;
using Warehouse.Application.Features.Inventory.GoodsIssues.Queries.GetGoodsIssues;
using Warehouse.Server.Controllers;

namespace Warehouse.Server.Tests.Controllers;

public sealed class GoodsIssuePrintTests
{
    [Theory]
    [InlineData(nameof(GoodsIssuesController.PrintItems))]
    [InlineData(nameof(GoodsIssuesController.PrintIssues))]
    public void ListPrint_RequiresReadAndExportPermissions(string action)
    {
        var policies = typeof(GoodsIssuesController).GetMethod(action)!
            .GetCustomAttributes<AuthorizeAttribute>().Select(attribute => attribute.Policy).ToArray();
        Assert.Contains(PermissionPolicyNames.Inventory.GoodsIssuesRead, policies);
        Assert.Contains(PermissionPolicyNames.Inventory.GoodsIssuesExport, policies);
    }

    [Fact]
    public async Task ListPrint_ReadsEveryFilteredPage_AndPreservesFiltersSortAndColumns()
    {
        var sender = Substitute.For<ISender>();
        var service = Substitute.For<IGoodsIssueListPdfService>();
        var query = new GetGoodsIssueItemsQuery { Search = "کالا", SortBy = "quantity", SortDescending = true, PageNumber = 9, PageSize = 10 };
        sender.Send(Arg.Any<GetGoodsIssueItemsQuery>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var page = call.Arg<GetGoodsIssueItemsQuery>();
            Assert.Equal(query.Search, page.Search);
            Assert.Equal(query.SortBy, page.SortBy);
            Assert.True(page.SortDescending);
            Assert.Equal(100, page.PageSize);
            var rows = Enumerable.Range((page.PageNumber - 1) * 100, page.PageNumber == 1 ? 100 : 1)
                .Select(index => new GoodsIssueItemRowSummary { ProductCode = "P-" + index }).ToArray();
            return Result<GoodsIssueItemRowListResult>.Success(new(rows, 500, 101, page.PageNumber, 100));
        });
        service.GenerateItemsAsync(Arg.Any<IReadOnlyList<GoodsIssueItemRowSummary>>(), Arg.Any<IReadOnlyList<string>>(), default)
            .Returns(new byte[] { 1, 2 });
        var controller = Controller(sender);
        var result = Assert.IsType<FileContentResult>(await controller.PrintItems(query,
            ["productCode", "id", "actions", "productCode"], service, default));
        Assert.Equal("application/pdf", result.ContentType);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl);
        await service.Received(1).GenerateItemsAsync(
            Arg.Is<IReadOnlyList<GoodsIssueItemRowSummary>>(rows => rows.Count == 101 && rows[100].ProductCode == "P-100"),
            Arg.Is<IReadOnlyList<string>>(columns => columns.SequenceEqual(new[] { "productCode", "id" })), default);
        await sender.Received(2).Send(Arg.Any<GetGoodsIssueItemsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListPrint_DocumentsUseTheFilteredDocumentQuery()
    {
        var sender = Substitute.For<ISender>();
        var service = Substitute.For<IGoodsIssueListPdfService>();
        sender.Send(Arg.Any<GetGoodsIssuesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<GoodsIssueListResult>.Success(new([new() { IssueNumber = "OUT-1" }], 100, 1, 1, 100)));
        service.GenerateIssuesAsync(Arg.Any<IReadOnlyList<GoodsIssueSummary>>(), Arg.Any<IReadOnlyList<string>>(), default)
            .Returns(new byte[] { 1 });
        Assert.IsType<FileContentResult>(await Controller(sender).PrintIssues(
            new() { Search = "OUT-1" }, ["issueNumber"], service, default));
        await sender.Received(1).Send(Arg.Is<GetGoodsIssuesQuery>(query => query.Search == "OUT-1" && query.PageNumber == 1 && query.PageSize == 100), default);
    }

    [Fact]
    public async Task ListPrint_RejectsEmptyColumnSelection()
    {
        var sender = Substitute.For<ISender>();
        Assert.IsType<BadRequestObjectResult>(await Controller(sender).PrintItems(new(), ["actions"],
            Substitute.For<IGoodsIssueListPdfService>(), default));
        await sender.DidNotReceive().Send(Arg.Any<GetGoodsIssueItemsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Print_RequiresReadAndExportPermissions()
    {
        var policies = typeof(GoodsIssuesController).GetMethod(nameof(GoodsIssuesController.Print))!
            .GetCustomAttributes<AuthorizeAttribute>().Select(attribute => attribute.Policy).ToArray();
        Assert.Contains(PermissionPolicyNames.Inventory.GoodsIssuesRead, policies);
        Assert.Contains(PermissionPolicyNames.Inventory.GoodsIssuesExport, policies);
    }

    [Fact]
    public async Task Print_ReturnsEntireDocumentPdfInline_AndDisablesCaching()
    {
        var sender = Substitute.For<ISender>();
        var service = Substitute.For<IGoodsIssuePdfService>();
        var issue = new GoodsIssueSummary { Id = Guid.NewGuid(), IssueNumber = "OUT-1" };
        var bytes = "%PDF-1.7\n%%EOF"u8.ToArray();
        sender.Send(Arg.Is<GetGoodsIssueByIdQuery>(query => query.Id == issue.Id), Arg.Any<CancellationToken>())
            .Returns(Result<GoodsIssueSummary>.Success(issue));
        service.GenerateAsync(issue, Arg.Any<CancellationToken>()).Returns(bytes);
        var controller = Controller(sender);

        var response = Assert.IsType<FileContentResult>(await controller.Print(issue.Id, service, default));

        Assert.Equal("application/pdf", response.ContentType);
        Assert.Equal(bytes, response.FileContents);
        Assert.True(string.IsNullOrEmpty(response.FileDownloadName));
        Assert.Equal("no-store", controller.Response.Headers.CacheControl);
        await service.Received(1).GenerateAsync(issue, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Print_MissingIssueReturnsNotFound_AndDoesNotConvert()
    {
        var sender = Substitute.For<ISender>();
        sender.Send(Arg.Any<GetGoodsIssueByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<GoodsIssueSummary>.Error("پیدا نشد"));
        var service = Substitute.For<IGoodsIssuePdfService>();
        Assert.IsType<NotFoundObjectResult>(await Controller(sender).Print(Guid.NewGuid(), service, default));
        await service.DidNotReceive().GenerateAsync(Arg.Any<GoodsIssueSummary>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, 503)]
    [InlineData(true, 504)]
    public async Task Print_ConverterFailureReturnsActionableError(bool timeout, int expectedStatus)
    {
        var sender = Substitute.For<ISender>();
        sender.Send(Arg.Any<GetGoodsIssueByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<GoodsIssueSummary>.Success(new GoodsIssueSummary()));
        var service = Substitute.For<IGoodsIssuePdfService>();
        service.GenerateAsync(Arg.Any<GoodsIssueSummary>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<byte[]>(timeout ? new TimeoutException() : new ExcelToPdfConversionException("missing executable")));
        var response = Assert.IsType<ObjectResult>(await Controller(sender).Print(Guid.NewGuid(), service, default));
        Assert.Equal(expectedStatus, response.StatusCode);
    }

    private static GoodsIssuesController Controller(ISender sender) => new(sender, Substitute.For<IAuthorizationService>())
    { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
}
