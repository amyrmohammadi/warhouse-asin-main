---
name: warehouse-excel-pdf-printing
description: The document pipeline of this app — ClosedXML fills embedded Persian Excel templates, LibreOffice converts them to PDF for scheduled forms, lists and receipts; plus the Excel import/export paths, LibreOffice options and limits, input hardening, error→HTTP mapping, temp-file cleanup, and which parts need LibreOffice installed to test.
whenToUse: Changing a printed form, adding a print/export/import endpoint, debugging 503/504 on print, or configuring LibreOffice on a server.
---

# Excel → PDF printing, import & export

Authoritative doc: `docs/excel-to-pdf.md` (Persian). Read it before changing the conversion service or deployment; this skill is the code map.

## Architecture

```
Controller (byte[]/File result)
  └─ I*PdfService (Infrastructure/Documents, Singleton)
       ├─ ClosedXML: clone an embedded .xlsx template, fill cells  → byte[] workbook
       └─ IExcelToPdfService.ConvertAsync(workbookBytes)            (LibreOfficeExcelToPdfService)
            └─ ExcelInputValidator → temp dir {GUID} → soffice.com/.exe --convert-to pdf
```

- `IExcelToPdfService.ConvertAsync(byte[] excelBytes, CancellationToken)` — the only conversion entry point; `LibreOfficeExcelToPdfService` is a singleton with a shared `SemaphoreSlim` (`MaxConcurrentConversions`).
- Fillers: `GoodsIssuePdfService` (permit form for a goods issue, template `GoodsIssuePermit.xlsx`), `InvoicePdfService` (finance-delivery list, `InvoiceFinanceDelivery.xlsx`, 25 rows per page, extra sheets cloned per 25, A4 `B1:E33` print area, `FitToPages(1,1)`, RTL + per-column reading order, Persian digits/dates), `GoodsReceiptListPdfService` (generic list/table print).
- Permit layout: 11 data rows from `FirstDataRow = 9`; the template pre-fills numbers 1–11 in column A, so unused slots go through `ClearEmptyRow` — text cleared and borders reduced to the **outer frame** (`GetBorderVariant`: column A's left + column J's right edge), so the area under the last item is white space inside the frame, not boxed rows; leftover height spreads over them (0-height rows hidden); `pages` never holds an item-less sheet; over-tall rows are clamped.
- Templates are **embedded resources** declared in `Warehouse.Infrastructure.csproj` (`Documents/Templates/*.xlsx`) and read via `Assembly.GetManifestResourceStream("Warehouse.Infrastructure.Documents.Templates.<Name>.xlsx")`. Renaming a file or the `LogicalName` breaks print with "template is missing".
- Print columns are whitelisted: `GoodsReceiptPrintColumns`, `GoodsReceiptPrintColumn`, and the client sends `?columns=a&columns=b`.

## Print/export endpoints

| Endpoint | Permission | Result |
|---|---|---|
| `GET endpoint/inventory/goods-receipts/items/print` | `GoodsReceiptsPrint` | PDF of item rows |
| `GET endpoint/inventory/goods-receipts/print` | `GoodsReceiptsPrint` | PDF of receipts |
| `GET endpoint/inventory/goods-receipts/items/export` | `GoodsReceiptsExport` | `.xlsx` |
| `GET endpoint/inventory/goods-issues/{id}/pdf` | `GoodsIssuesRead` | PDF permit for one issue |
| `GET endpoint/inventory/goods-issues/items/export` | `GoodsIssuesExport` | `.xlsx` |
| `POST endpoint/inventory/invoices/print` | `InvoicesPrint` | PDF of many invoices (≤500), `SendToFinance` also advances status |

Controller shape for PDFs:

```csharp
try { Response.Headers.CacheControl = "no-store"; return File(pdf, "application/pdf"); }
catch (TimeoutException) { return Problem(504, "…"); }
catch (ExcelToPdfConversionException) { return Problem(503, "…"); }
```

Large sets are streamed by paging the MediatR query (`ExportBatchSize` 100 for issues, 500 for receipts) and accumulating rows — never by raising `PageSize` above 100. Excel export returns `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`.

Client: `src/utils/pdfPrint.ts` (blob → object URL → print/open, revokes URL), `src/utils/download.ts`; export buttons are gated by the export permission and pass the current filters + visible columns.

## Excel import

`POST endpoint/inventory/goods-receipts/import`, `.../goods-issues/import`, `endpoint/master-data/products/import`, `.../suppliers/import`.

- `multipart/form-data`, field `File`, `[RequestSizeLimit(51 * 1024 * 1024)]`, and the command enforces `MaxFileSizeBytes = 50 MB`.
- Reader/handler pairs: `GoodsReceiptExcelReader` + `ImportGoodsReceiptsCommandHandler`, `GoodsIssueExcelReader`, `ImportProductsCommandHandler`, `ImportSuppliersCommandHandler`.
- `ExcelInputValidator.ValidateAsync(bytes, LibreOfficeOptions, token)` runs **before** ClosedXML parses anything: ZIP signature + component list + real workbook content-type + DTD/XXE-free XML, size/entry-count/compression-ratio caps; XLS is accepted only after OLE/DIFAT/FAT header checks. Rejects XLSX with external links, data connections, macros, `WEBSERVICE`/`IMAGE`/`RTD`/`DDE` formulas; CSV/XLSB/XLSM/encrypted files are unsupported.
- Results are summaries, not transactions across rows: e.g. `GoodsReceiptImportSummary { processedRowCount, importedReceiptCount, importedItemCount, createdDelivererCount, invalidRows[] }` — the UI must display `invalidRows`.
- Imports create master data on the fly (deliverers, suppliers, products) — check the handler before assuming referential failures.
- Goods receipt import takes `canManageInvoice`/`canManageReceipt` booleans derived from the caller's permissions, because the sheet may set invoice/receipt fields. Preserve that mechanism when touching import.

## LibreOffice configuration (`LibreOffice` section, `LibreOfficeOptions`)

`ExecutablePath` (must be absolute), `TempRootPath` (default `App_Data\ExcelToPdf` **beside the application files**; a relative value is resolved against the content root via `LibreOfficeOptions.ResolveTempRootPath()`, an absolute one is used as-is), `TimeoutSeconds` 90 (1–3600, counted **after** acquiring the semaphore), `MaxConcurrentConversions` 2 (1–16), `MaxInputSizeMegabytes` 50, `MaxOutputSizeMegabytes` 100, `MaxUncompressedSizeMegabytes` 256, `MaxArchiveEntries` 10000, `MaxCompressionRatio` 1000, `StaleDirectoryAgeHours` 24.

The temp root deliberately avoids the launching account's `%TEMP%`: a service or sandboxed host usually cannot write it, which surfaced as `UnauthorizedAccessException` → 503. Conversion errors log the failing `stage` and resolved path.

Validated with `ValidateDataAnnotations()` + an executable-must-be-absolute rule + "temp root must resolve to an absolute path" and `ValidateOnStart()`; a missing LibreOffice only fails the conversion. Concurrency is per process.

Conversion uses the `calc_pdf_Export` filter with a private user profile (macros/active content disabled, link update = never), passes arguments via `ArgumentList` without a shell, and writes into a per-job GUID folder with a `.lease` file so active jobs are never deleted. `ExcelToPdfTempCleanupService` (hosted service) sweeps on startup and hourly.

Error contract: `ArgumentNullException` (null), `ArgumentException` (empty), `ExcelToPdfConversionException` (bad format, limits, LibreOffice missing, conversion failure), `TimeoutException` (deadline), `OperationCanceledException` (caller). Timeout/cancel kills the process tree; cleanup retries 3× in `finally` without masking the original error. Never log cell contents, original file names or parser messages.

## Tests

`Warehouse.Infrastructure.Tests/Documents/`: `ExcelToPdfTests` (validator + limits), `GoodsIssuePdfServiceTests`, `InvoicePdfServiceTests`, `GoodsReceiptListPdfServiceTests` (workbook structure asserts), `OfficeProcessRunnerTests`, `LibreOfficeIntegrationTests` (tagged `Category=LibreOfficeIntegration`, one test needs `EXCEL_TO_PDF_LIBREOFFICE_PATH`).

```powershell
dotnet test Warehouse.Infrastructure.Tests --filter 'Category!=LibreOfficeIntegration'
```

When changing a template or a filler, assert the **cell values/merges/print area** in a unit test (no LibreOffice needed), then eyeball one real PDF: Persian shaping and fonts can only be judged from output, and `artifacts/invoice-print/` holds previous samples (`invoices-1.pdf`, `invoices-26.pdf` + PNGs) for comparison.
