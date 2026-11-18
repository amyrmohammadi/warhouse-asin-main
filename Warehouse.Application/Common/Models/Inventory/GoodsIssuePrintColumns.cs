namespace Warehouse.Application.Common.Models.Inventory;

public sealed record GoodsIssuePrintColumn(string Key, string Title);

public static class GoodsIssuePrintColumns
{
    public static IReadOnlyList<GoodsIssuePrintColumn> Items { get; } =
    [
        new("id", "ردیف"), new("issuedAtUtc", "تاریخ خروج"), new("issueNumber", "کد خروج"),
        new("issueDescription", "توضیحات کلی"), new("productCode", "کد کالا"), new("productTitle", "عنوان کالا"),
        new("quantity", "تعداد"), new("warehouseTitle", "انبار خروج"), new("assetNumber", "شماره اموال"),
        new("destinationTitle", "مقصد"), new("shippingLocationTitle", "مکان ارسال"), new("exitReason", "علت خروج"),
        new("description", "توضیحات"), new("deliveringUnit", "واحد تحویل‌دهنده"), new("isReturnable", "برگشت دارد"),
        new("returnAtUtc", "تاریخ عودت"), new("issuerFullName", "خارج‌کننده")
    ];

    public static IReadOnlyList<GoodsIssuePrintColumn> Issues { get; } =
    [
        new("id", "ردیف"), new("issueNumber", "کد خروج"), new("issuedAtUtc", "تاریخ خروج"),
        new("issuerFullName", "خارج‌کننده"), new("description", "توضیحات کلی"), new("itemCount", "تعداد اقلام")
    ];
}
