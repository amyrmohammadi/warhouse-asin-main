using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Domain.Common;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.GoodsReceipts.Commands.ImportGoodsReceipts;

internal sealed class ImportGoodsReceiptsCommandHandler(
    IUnitOfWork<Guid> unitOfWork, Common.Interfaces.IInventoryMovementService inventory)
    : IRequestHandler<ImportGoodsReceiptsCommand, Result<GoodsReceiptImportSummary>>
{
    public async Task<Result<GoodsReceiptImportSummary>> Handle(
        ImportGoodsReceiptsCommand request,
        CancellationToken token)
    {
        List<GoodsReceiptExcelReader.Row> rows;

        try
        {
            rows = GoodsReceiptExcelReader.Read(
                request.FileContent,
                token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return Result<GoodsReceiptImportSummary>.Error(
                "فایل Excel معتبر نیست یا امکان خواندن آن وجود ندارد.");
        }

        if (rows.Count == 0)
        {
            return Result<GoodsReceiptImportSummary>.Error(
                "هیچ ردیف ورودی کالا در فایل پیدا نشد.");
        }

        // اعتبارسنجی تمام ردیف‌ها
        var validation =
            await GoodsReceiptImportValidation.ValidateAsync(
                rows,
                unitOfWork,
                request.CanManageInvoice,
                request.CanManageReceipt,
                token);

        // در صورت وجود خطا، هیچ اطلاعاتی ثبت نمی‌شود
        if (validation.Errors.Count > 0)
        {
            return Result<GoodsReceiptImportSummary>.Success(
                new GoodsReceiptImportSummary
                {
                    ProcessedRowCount = rows.Count,

                    InvalidRows = validation.Errors
                        .GroupBy(error => error.RowNumber)
                        .OrderBy(group => group.Key)
                        .Select(group =>
                            new GoodsReceiptImportRowError(
                                group.Key,
                                string.Join(
                                    " ",
                                    group.Select(e => e.Message))))
                        .ToArray()
                });
        }

        // اشخاص موجود بر اساس نام
        var peopleByName = validation.People
            .GroupBy(p =>
                TextComparison.CreateCompactKey(p.FullName))
            .ToDictionary(
                g => g.Key,
                g => g.First());

        var newPeople = 0;
        var importedReceipts = 0;
        var importedItems = 0;

        // کش فاکتورها — کلید سه‌گانه (شماره فاکتور، طرف حساب، تاریخ ورود)
        // توسط ReceiptInvoiceResolver ساخته می‌شود و بین همه ردیف‌ها و گروه‌ها مشترک است.
        var invoicesByKey = new Dictionary<string, Invoice>(StringComparer.Ordinal);

        await unitOfWork.BeginSerializableTransaction(token);

        try
        {
            var requestedPageNumbers = validation.Rows
                .Select(row => row.Source.PageNumber.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var receiptRepository = unitOfWork.Repository<GoodsReceipt>();
            if (await receiptRepository.CountAsync(
                    receiptRepository.Entities.Where(receipt =>
                        requestedPageNumbers.Contains(receipt.PageNumber)),
                    token) > 0)
            {
                await unitOfWork.RollBackTransaction(token);
                return Result<GoodsReceiptImportSummary>.Error(
                    "یک یا چند شماره صفحه هم‌زمان توسط کاربر دیگری ثبت شده است. " +
                    "شماره صفحه را در فهرست ورودی کالا پیدا کنید و کالا را به همان سند اضافه کنید.");
            }

            // ردیف‌های هر شماره صفحه در یک سند واحد ادغام می‌شوند.
            // ترتیب گروه‌ها بر اساس اولین ظهور در فایل حفظ می‌شود.
            var pageGroups = validation.Rows
                .GroupBy(row => row.Source.PageNumber.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (var group in pageGroups)
            {
                token.ThrowIfCancellationRequested();

                var groupRows = group.ToArray();
                var firstRow = groupRows[0];

                // یافتن یا ایجاد شخص تحویل‌دهنده (بر اساس اولین ردیف گروه)
                if (!peopleByName.TryGetValue(
                        firstRow.DelivererKey,
                        out var person))
                {
                    person = new Person(
                        firstRow.Source.Deliverer,
                        string.Empty);

                    await unitOfWork
                        .Repository<Person>()
                        .AddAsync(person, token);

                    peopleByName.Add(
                        firstRow.DelivererKey,
                        person);

                    newPeople++;
                }

                // شماره درخواست اختیاری (از اولین ردیف گروه)
                var requestNumber =
                    firstRow.Source.RequestNumber?.Trim();

                if (string.IsNullOrWhiteSpace(requestNumber))
                {
                    requestNumber = null;
                }

                // ایجاد یک سند برای کل گروه (شماره صفحه یکسان)
                var receipt = new GoodsReceipt(
                    firstRow.Source.Date!.Value,
                    requestNumber,
                    person.Id,
                    group.Key
                );

                // همه ردیف‌های گروه به همین سند اضافه می‌شوند
                foreach (var row in groupRows)
                {
                    token.ThrowIfCancellationRequested();

                    Invoice? invoice = null;
                    if (row.InvoiceStatus == Domain.Enums.InvoiceStatus.HasInvoice)
                    {
                        var invoiceNumber = Invoice.NormalizeNumber(row.Source.InvoiceNumber);
                        var receiptDate = Invoice.GetReceiptDate(row.Source.Date!.Value);

                        // ReceiptInvoiceResolver خودش کلید سه‌گانه
                        // (شماره فاکتور، طرف حساب، تاریخ ورود) را می‌سازد و کش می‌کند.
                        // ردیف‌های با این سه مقدار یکسان، همان Invoice را برمی‌گردانند.
                        // طرف حساب این ردیف روی خود Invoice می‌نشیند (نه روی آیتم).
                        var resolved = await Invoices.ReceiptInvoiceResolver.ResolveAsync(
                            unitOfWork,
                            invoiceNumber,
                            row.SupplierId,
                            receiptDate,
                            invoicesByKey,
                            token);

                        if (resolved.Error is not null)
                        {
                            await unitOfWork.RollBackTransaction(token);
                            return Result<GoodsReceiptImportSummary>.Error(
                                $"ردیف {row.Source.Number} - فاکتور «{invoiceNumber}»: {resolved.Error}");
                        }

                        invoice = resolved.Invoice!;

                        if (invoice.IsLocked)
                        {
                            await unitOfWork.RollBackTransaction(token);
                            return Result<GoodsReceiptImportSummary>.Error(
                                $"ردیف {row.Source.Number} - فاکتور «{invoice.InvoiceNumber}»: {Invoice.LockedMessage}");
                        }
                    }

                    receipt.AddItem(
                        row.ProductId,
                        row.WarehouseId,
                        row.InvoiceStatus,
                        invoice,
                        request.CanManageReceipt ? row.Source.ReceiptNumber : null,
                        row.Source.Quantity!.Value,
                        null,
                        row.Source.Description,
                        0
                    );

                    // طرف حساب ردیف بدون فاکتور فقط روی آیتم رسید ثبت می‌شود،
                    // نه روی جدول Invoice.
                    if (row.InvoiceStatus != Domain.Enums.InvoiceStatus.HasInvoice && row.SupplierId.HasValue)
                    {
                        var supplier = await unitOfWork.Repository<Supplier>()
                            .GetByIdAsync(row.SupplierId.Value, token);

                        receipt.Items.Last().SetSupplier(supplier);
                    }
                }

                await unitOfWork
                    .Repository<GoodsReceipt>()
                    .AddAsync(receipt, token);

                var inventoryResult = await inventory.SynchronizeGoodsReceiptAsync(receipt.Id, receipt.Items.ToArray(), token);
                if (!inventoryResult.IsSuccess)
                {
                    await unitOfWork.RollBackTransaction(CancellationToken.None);
                    return Result<GoodsReceiptImportSummary>.Error(inventoryResult.Messages);
                }
                importedReceipts++;
                importedItems += groupRows.Length;
            }

            await unitOfWork.SaveAsync(token);
            await unitOfWork.CommitTransaction(token);
        }
        catch
        {
            await unitOfWork.RollBackTransaction(
                CancellationToken.None);

            throw;
        }

        return Result<GoodsReceiptImportSummary>.Success(
            new GoodsReceiptImportSummary
            {
                ProcessedRowCount = rows.Count,
                ImportedReceiptCount = importedReceipts,
                ImportedItemCount = importedItems,
                CreatedDelivererCount = newPeople
            });
    }
}