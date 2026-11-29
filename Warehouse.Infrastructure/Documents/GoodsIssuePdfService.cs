using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Models.Inventory;
using  Warehouse.Domain.Enums;

namespace Warehouse.Infrastructure.Documents;

public sealed class GoodsIssuePdfService(IExcelToPdfService excelToPdfService) : IGoodsIssuePdfService
{
    public Task<byte[]> GenerateAsync(GoodsIssueSummary issue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return excelToPdfService.ConvertAsync(CreateWorkbook(issue, cancellationToken), cancellationToken);
    }

    internal static byte[] CreateWorkbook(GoodsIssueSummary issue, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var template = typeof(GoodsIssuePdfService).Assembly.GetManifestResourceStream(
            "Warehouse.Infrastructure.Documents.Templates.GoodsIssuePermit.xlsx")
            ?? throw new InvalidOperationException("The goods issue print template is missing.");
        using var source = new ZipArchive(template, ZipArchiveMode.Read);
        var parts = source.Entries.ToDictionary(entry => entry.FullName, entry =>
        {
            using var content = entry.Open();
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            return copy.ToArray();
        }, StringComparer.Ordinal);
        var originalSheet = ReadXml(parts, "xl/worksheets/sheet1.xml");
        var footerRow = originalSheet.Descendants(Main + "mergeCell")
            .Select(cell => (string?)cell.Attribute("ref"))
            .Where(reference => reference is not null && reference.StartsWith('A'))
            .Select(reference => reference!.Split(':'))
            .Where(range => range.Length == 2 && range[1].StartsWith('J'))
            .Select(range => int.Parse(range[0][1..], CultureInfo.InvariantCulture))
            .Where(row => row > FirstDataRow)
            .Min();
        var rowsPerPage = footerRow - FirstDataRow;
        var signatureRow = footerRow + 1;
        var originalRelations = ReadXml(parts, "xl/worksheets/_rels/sheet1.xml.rels");
        var workbook = ReadXml(parts, "xl/workbook.xml");
        var relations = ReadXml(parts, "xl/_rels/workbook.xml.rels");
        var types = ReadXml(parts, "[Content_Types].xml");
        var styles = ReadXml(parts, "xl/styles.xml");
        var sharedStrings = ReadXml(parts, "xl/sharedStrings.xml").Root!.Elements(Main + "si")
            .Select(item => string.Concat(item.Descendants(Main + "t").Select(text => text.Value))).ToArray();
        var rightToLeftStyles = new Dictionary<string, string>();
        var emptyRowStyles = new Dictionary<string, string>();
        var emptyRowBorders = new Dictionary<string, string>();

        // برای هر اندازه‌ی فونت یک مجموعه استایل (سلول معمولی + سلول تاریخ)
        var styleSets = FontSizes.ToDictionary(size => size, size =>
        {
            var cell = CreateDataStyles(styles, originalSheet, footerRow, size);
            var date = CreateDataStyles(styles, originalSheet, footerRow, Math.Max(8, size - 4));
            return (Cell: cell, Date: cell.ToDictionary(style => style.Value, style => date[style.Key]));
        });

        // بودجه‌ی ارتفاع = مجموع ارتفاع ردیف‌های داده در قالب اصلی
        var defaultHeight = (double?)originalSheet.Descendants(Main + "sheetFormatPr")
            .FirstOrDefault()?.Attribute("defaultRowHeight") ?? 15;
        var budget = Enumerable.Range(FirstDataRow, rowsPerPage).Sum(rowNumber =>
        {
            var element = originalSheet.Descendants(Main + "row")
                .FirstOrDefault(x => (int?)x.Attribute("r") == rowNumber);
            return (double?)element?.Attribute("ht") ?? defaultHeight;
        });

        var printRows = CreatePrintRows(issue, budget, token);

        // صفحه‌بندی بر اساس ارتفاع؛ هر آیتم کامل در یک ردیف و هیچ‌وقت نصفه نمی‌شود
        var pages = new List<List<PrintRow>>();
        var current = new List<PrintRow>();
        var used = 0.0;
        foreach (var printRow in printRows)
        {
            // A row taller than one form is clipped to the page instead of overflowing it, so a
            // single form can never spill its footer onto a second, item-less page.
            var height = Math.Min(printRow.Height, budget);
            if (current.Count > 0 && (used + height > budget || current.Count >= rowsPerPage))
            {
                pages.Add(current);
                current = [];
                used = 0;
            }
            current.Add(printRow with { Height = height });
            used += height;
        }
        if (current.Count > 0) pages.Add(current);
        // هیچ صفحه‌ای که ردیف کالا ندارد چاپ نمی‌شود؛ فقط سند بدون کالا یک صفحهٔ خالی می‌گیرد.
        pages.RemoveAll(page => page.Count == 0);
        if (pages.Count == 0) pages.Add([]);
        var pageCount = pages.Count;

        var sheetNames = new List<string>();
        var originalName = workbook.Root!.Element(Main + "sheets")!.Element(Main + "sheet")!.Attribute("name")!.Value;
        for (var page = 0; page < pageCount; page++)
        {
            token.ThrowIfCancellationRequested();
            var sheet = new XDocument(originalSheet);
            ConfigurePrintLayout(sheet);
            var sheetName = page == 0 ? originalName : $"{originalName} {PersianDigits((page + 1).ToString(CultureInfo.InvariantCulture))}";
            sheetNames.Add(sheetName);
            SetText(sheet, "A6", "شماره: " + issue.IssueNumber);
            SetText(sheet, "E6", "تاریخ: " + PersianDate(issue.IssuedAtUtc));
            SetText(sheet, "A" + footerRow, $"خروج اقلام و کالاهای فوق توسط آقای {issue.IssuerFullName} با وسیله نقلیه/ بدون وسیله نقلیه به شماره شهربانی .......................... بلامانع است.");
            SetText(sheet, "A" + signatureRow, "خارج‌کننده: " + issue.IssuerFullName);

            var pageRows = pages[page];
            for (var slot = 0; slot < rowsPerPage; slot++)
            {
                var rowNumber = FirstDataRow + slot;
                if (slot >= pageRows.Count)
                {
                    // ردیف خالی: متن پاک می‌شود و فقط کادر چپ/راست جدول نگه داشته می‌شود.
                    ClearEmptyRow(sheet, rowNumber, styles, emptyRowStyles, emptyRowBorders);
                    continue;
                }

                var row = pageRows[slot];
                var set = styleSets[row.FontSize];
                ClearRow(sheet, rowNumber, set.Cell);
                SetText(sheet, "A" + rowNumber, row.Number, set.Cell);
                SetText(sheet, "B" + rowNumber, row.Product, set.Cell);
                SetText(sheet, "D" + rowNumber, row.Quantity, set.Cell);
                SetText(sheet, "E" + rowNumber, row.ReturnDate, set.Date);
                SetText(sheet, "F" + rowNumber, row.Description, set.Cell);
                SetRowHeight(sheet, rowNumber, row.Height);
            }

            // ردیف‌های خالی: باقی‌مانده‌ی بودجه بینشان تقسیم می‌شود تا ارتفاع کل صفحه ثابت بماند.
            // اگر جا نمانده باشد، ردیف‌ها پنهان می‌شوند تا صفحه به صفحهٔ بعد سرریز نکند.
            var emptySlots = rowsPerPage - pageRows.Count;
            if (emptySlots > 0)
            {
                var remaining = budget - pageRows.Sum(row => row.Height);
                var emptyHeight = remaining > 0 ? remaining / emptySlots : 0;
                for (var slot = pageRows.Count; slot < rowsPerPage; slot++)
                    SetRowHeight(sheet, FirstDataRow + slot, emptyHeight);
            }

            var sheetPath = $"xl/worksheets/sheet{page + 1}.xml";
            if (page > 0)
            {
                var view = sheet.Root!.Element(Main + "sheetViews")?.Element(Main + "sheetView");
                view?.SetAttributeValue("tabSelected", "0");
                var sheetRelationId = $"rIdGoodsIssuePage{page + 1}";
                workbook.Root.Element(Main + "sheets")!.Add(new XElement(Main + "sheet",
                    new XAttribute("name", sheetName), new XAttribute("sheetId", page + 1),
                    new XAttribute(OfficeRelations + "id", sheetRelationId)));
                workbook.Root.Element(Main + "definedNames")!.Add(new XElement(Main + "definedName",
                    new XAttribute("name", "_xlnm.Print_Area"), new XAttribute("localSheetId", page),
                    $"'{sheetName}'!$A$1:$J${signatureRow}"));
                relations.Root!.Add(new XElement(PackageRelations + "Relationship",
                    new XAttribute("Id", sheetRelationId), new XAttribute("Type", OfficeRelations.NamespaceName + "/worksheet"),
                    new XAttribute("Target", $"worksheets/sheet{page + 1}.xml")));
                AddContentType(types, "/" + sheetPath,
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
                var sheetRelations = new XDocument(originalRelations);
                sheetRelations.Root!.Elements().Single(element => element.Attribute("Type")!.Value.EndsWith("/drawing", StringComparison.Ordinal))
                    .SetAttributeValue("Target", $"../drawings/drawing{page + 1}.xml");
                parts[$"xl/worksheets/_rels/sheet{page + 1}.xml.rels"] = WriteXml(sheetRelations);
                parts[$"xl/drawings/drawing{page + 1}.xml"] = parts["xl/drawings/drawing1.xml"];
                parts[$"xl/drawings/_rels/drawing{page + 1}.xml.rels"] = parts["xl/drawings/_rels/drawing1.xml.rels"];
                AddContentType(types, $"/xl/drawings/drawing{page + 1}.xml",
                    "application/vnd.openxmlformats-officedocument.drawing+xml");
            }
            SetRightToLeftTextDirection(sheet, styles, sharedStrings, rightToLeftStyles);
            parts[sheetPath] = WriteXml(sheet);
        }
        foreach (var area in workbook.Descendants(Main + "definedName")
                     .Where(name => (string?)name.Attribute("name") == "_xlnm.Print_Area"))
        {
            var page = (int?)area.Attribute("localSheetId") ?? 0;
            area.Value = $"'{sheetNames[page].Replace("'", "''")}'!$A$1:$J${signatureRow}";
        }
        parts["xl/workbook.xml"] = WriteXml(workbook);
        parts["xl/_rels/workbook.xml.rels"] = WriteXml(relations);
        parts["[Content_Types].xml"] = WriteXml(types);
        parts["xl/styles.xml"] = WriteXml(styles);
        UpdateSheetMetadata(parts, sheetNames);
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var part in parts)
            {
                token.ThrowIfCancellationRequested();
                using var content = archive.CreateEntry(part.Key).Open();
                content.Write(part.Value);
            }
        return output.ToArray();
    }

    /// برای هر آیتم دقیقاً یک ردیف چاپی می‌سازد.
    /// بزرگ‌ترین فونتی که ردیف را در بودجه‌ی ارتفاع جا بدهد انتخاب می‌شود.
    private static List<PrintRow> CreatePrintRows(GoodsIssueSummary issue, double budget, CancellationToken token)
    {
        var rows = new List<PrintRow>();
        var number = 0;
        foreach (var item in issue.Items)
        {
            token.ThrowIfCancellationRequested();
            number++;

            var reason =  SingleLine(item.ExitReason.ToText());

            var destination = string.Join(" - ", new[] { item.DestinationTitle,item.ShippingLocationTitle  }
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => SingleLine(value!)));

            // خط اول ستون توضیحات: علت خروج - مقصد خروج
            var leading = new List<string>
            {
                $"علت خروج : {reason}  -  مقصد  : {destination}"
            };
            if (!string.IsNullOrWhiteSpace(item.AssetNumber))
                leading.Add($"کد اموال : {SingleLine(item.AssetNumber)}");

            var quantity = PersianDigits(item.Quantity.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', '/'))
                + (string.IsNullOrWhiteSpace(item.ProductUnitOfMeasureTitle)
                    ? "" : "\n" + item.ProductUnitOfMeasureTitle.Trim());
            var quantityLines = quantity.Count(c => c == '\n') + 1;

            var returnDate = item.IsReturnable && item.ReturnAtUtc.HasValue
                ? PersianDate(item.ReturnAtUtc.Value)
                : "";

            PrintRow? row = null;
            foreach (var fontSize in FontSizes)
            {
                var productChars = Math.Max(8, (int)(MaxProductCharsPerLine * 24.0 / fontSize));
                var descriptionChars = Math.Max(16, (int)(MaxDescriptionCharsPerLine * 24.0 / fontSize));

                // فقط برای تخمین تعداد خط‌ها (ارتفاع ردیف)
                var productLineCount = SplitText(item.ProductTitle ?? "", productChars).Count;
                var notesLineCount = SplitText(item.Description ?? "", descriptionChars, leading).Count;

                var lines = Math.Max(1, new[] { productLineCount, notesLineCount, quantityLines }.Max());
                var height = lines * fontSize * LineFactor + RowPadding;

                // متن واقعی: فقط بین پاراگراف‌ها \n دارد، شکستن داخل پاراگراف با خود Excel است
                row = new PrintRow(
                    PersianDigits(number.ToString(CultureInfo.InvariantCulture)),
                    JoinParagraphs(item.ProductTitle ?? ""),
                    JoinParagraphs(item.Description ?? "", leading),
                    quantity,
                    returnDate,
                    fontSize,
                    height);

                if (height <= budget) break;
            }

            rows.Add(row!);
        }
        return rows;
    }

    private static string SingleLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    /// پاراگراف‌ها را با \n به هم وصل می‌کند و داخل هر پاراگراف را دست نمی‌زند
    private static string JoinParagraphs(string text, IEnumerable<string>? leadingLines = null) =>
        string.Join('\n', (leadingLines ?? [])
            .Concat(text.Replace("\r", "").Split('\n'))
            .Select(paragraph => paragraph.Trim())
            .Where(paragraph => paragraph.Length > 0));
    /// متن را به خطوط حداکثر maxChars کاراکتری می‌شکند (بدون join کردن)
    private static List<string> SplitText(string text, int maxChars, IEnumerable<string>? leadingLines = null)
    {
        var paragraphs = (leadingLines ?? []).Concat(text.Replace("\r", "").Split('\n'));
        var lines = new List<string>();
        foreach (var paragraph in paragraphs)
        {
            var remaining = paragraph.Trim();
            while (remaining.Length > 0)
            {
                var elements = StringInfo.ParseCombiningCharacters(remaining);
                var length = elements.Length <= maxChars ? remaining.Length : elements[maxChars];
                if (length < remaining.Length)
                {
                    var space = remaining.LastIndexOf(' ', length - 1, length);
                    if (space > length / 2) length = space;
                }
                lines.Add(remaining[..length].Trim());
                remaining = remaining[length..].TrimStart();
            }
        }
        return lines;
    }

    private static Dictionary<string, string> CreateDataStyles(XDocument styles, XDocument sheet, int footerRow, int fontSize = 24)
    {
        var fonts = styles.Root!.Element(Main + "fonts")!;
        var font = new XElement(fonts.Elements().ElementAt(15));
        font.Element(Main + "sz")!.SetAttributeValue("val", fontSize);
        var fontId = fonts.Elements().Count();
        fonts.Add(font);
        fonts.SetAttributeValue("count", fontId + 1);
        var formats = styles.Root.Element(Main + "cellXfs")!;
        var result = new Dictionary<string, string>();
        var templateStyles = sheet.Descendants(Main + "row")
            .Where(row => (int)row.Attribute("r")! >= FirstDataRow && (int)row.Attribute("r")! < footerRow)
            .Elements(Main + "c").Select(cell => (int?)cell.Attribute("s") ?? 0).Distinct().ToArray();
        foreach (var index in templateStyles)
        {
            var style = new XElement(formats.Elements().ElementAt(index));
            style.SetAttributeValue("fontId", fontId);
            var alignment = style.Element(Main + "alignment")!;
            alignment.SetAttributeValue("wrapText", "1");
            alignment.SetAttributeValue("indent", "2");
            alignment.SetAttributeValue("horizontal", "right");
            alignment.SetAttributeValue("vertical", "center");
            style.SetAttributeValue("applyAlignment", "1");
            result[index.ToString(CultureInfo.InvariantCulture)] = formats.Elements().Count().ToString(CultureInfo.InvariantCulture);
            formats.Add(style);
        }
        formats.SetAttributeValue("count", formats.Elements().Count());
        return result;
    }

    private static void ConfigurePrintLayout(XDocument sheet)
    {
        var root = sheet.Root!;
        root.Element(Main + "sheetPr")!.Element(Main + "pageSetUpPr")!.SetAttributeValue("fitToPage", "1");
        var printOptions = root.Element(Main + "printOptions")!;
        printOptions.SetAttributeValue("horizontalCentered", "1");
        printOptions.SetAttributeValue("verticalCentered", "1");
        var margins = root.Element(Main + "pageMargins")!;
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margins.SetAttributeValue(side, "0.2");
        var setup = root.Element(Main + "pageSetup")!;
        setup.SetAttributeValue("paperSize", "11");
        setup.SetAttributeValue("orientation", "portrait");
        setup.SetAttributeValue("fitToWidth", "1");
        setup.SetAttributeValue("fitToHeight", "1");
        setup.SetAttributeValue("usePrinterDefaults", "0");
        setup.SetAttributeValue("scale", null);
        setup.SetAttributeValue("horizontalDpi", null);
        setup.SetAttributeValue("verticalDpi", null);
        setup.SetAttributeValue(OfficeRelations + "id", null);
    }

    private static void SetRightToLeftTextDirection(XDocument sheet, XDocument styles,
     string[] sharedStrings, Dictionary<string, string> rightToLeftStyles)
    {
        var formats = styles.Root!.Element(Main + "cellXfs")!;
        foreach (var cell in sheet.Descendants(Main + "c"))
        {
            var text = (string?)cell.Attribute("t") == "s"
                ? sharedStrings[(int)cell.Element(Main + "v")!]
                : string.Concat(cell.Descendants(Main + "t").Select(value => value.Value));

            if (string.IsNullOrWhiteSpace(text)) continue;

            var address = (string?)cell.Attribute("r") ?? "";
            var isQuantityColumn = address.StartsWith("D", StringComparison.Ordinal);

            if (!isQuantityColumn)
            {
                var originalStyle = (string?)cell.Attribute("s") ?? "0";
                if (!rightToLeftStyles.TryGetValue(originalStyle, out var rightToLeftStyle))
                {
                    var format = new XElement(formats.Elements().ElementAt(int.Parse(originalStyle, CultureInfo.InvariantCulture)));
                    var alignment = format.Element(Main + "alignment");
                    if (alignment is null)
                    {
                        alignment = new XElement(Main + "alignment");
                        var following = format.Elements().FirstOrDefault(element => element.Name.LocalName is "protection" or "extLst");
                        if (following is null) format.Add(alignment);
                        else following.AddBeforeSelf(alignment);
                    }
                    alignment.SetAttributeValue("readingOrder", "2");
                    format.SetAttributeValue("applyAlignment", "1");
                    rightToLeftStyle = formats.Elements().Count().ToString(CultureInfo.InvariantCulture);
                    formats.Add(format);
                    rightToLeftStyles.Add(originalStyle, rightToLeftStyle);
                }
                cell.SetAttributeValue("s", rightToLeftStyle);
            }
            else
            {
                var startsWithDigit = text.TrimStart().Length > 0 && char.IsDigit(text.TrimStart()[0]);
                var readingOrder = startsWithDigit ? "1" : "2";
                var originalStyle = (string?)cell.Attribute("s") ?? "0";
                var styleKey = originalStyle + ":" + readingOrder;
                if (!rightToLeftStyles.TryGetValue(styleKey, out var targetStyle))
                {
                    var format = new XElement(formats.Elements().ElementAt(int.Parse(originalStyle, CultureInfo.InvariantCulture)));
                    var alignment = format.Element(Main + "alignment");
                    if (alignment is null)
                    {
                        alignment = new XElement(Main + "alignment");
                        var following = format.Elements().FirstOrDefault(element => element.Name.LocalName is "protection" or "extLst");
                        if (following is null) format.Add(alignment);
                        else following.AddBeforeSelf(alignment);
                    }
                    alignment.SetAttributeValue("readingOrder", readingOrder);
                    format.SetAttributeValue("applyAlignment", "1");
                    targetStyle = formats.Elements().Count().ToString(CultureInfo.InvariantCulture);
                    formats.Add(format);
                    rightToLeftStyles.Add(styleKey, targetStyle);
                }
                cell.SetAttributeValue("s", targetStyle);
            }
        }
        formats.SetAttributeValue("count", formats.Elements().Count());
    }

    private static void SetText(XDocument sheet, string address, string text, Dictionary<string, string>? styles = null)
    {
        var cell = FindOrAddCell(sheet, address);
        if (styles is not null && styles.TryGetValue((string?)cell.Attribute("s") ?? "", out var style))
            cell.SetAttributeValue("s", style);
        cell.SetAttributeValue("t", "inlineStr");
        cell.ReplaceNodes(new XElement(Main + "is", new XElement(Main + "t",
            new XAttribute(XNamespace.Xml + "space", "preserve"), text)));
    }

    /// <summary>پاک کردن ستون‌های دادهٔ یک ردیف؛ قالب این ستون‌ها را از پیش پر کرده است.</summary>
    private static void ClearRow(XDocument sheet, int rowNumber, Dictionary<string, string>? styles = null)
    {
        foreach (var column in DataColumns)
            SetText(sheet, column + rowNumber.ToString(CultureInfo.InvariantCulture), "", styles);
    }

    /// <summary>
    /// ردیف استفاده‌نشده: متن سلول‌ها پاک می‌شود و فقط کادر بیرونی چپ/راست جدول می‌ماند؛ خطوط
    /// داخلی حذف می‌شوند تا زیر آخرین کالا یک فضای سفید داخل همان کادر ایجاد شود.
    /// </summary>
    private static void ClearEmptyRow(XDocument sheet, int rowNumber, XDocument styles,
        Dictionary<string, string> styleCache, Dictionary<string, string> borderCache)
    {
        var suffix = rowNumber.ToString(CultureInfo.InvariantCulture);
        foreach (var column in AllColumns)
        {
            var address = column + suffix;
            var cell = FindOrAddCell(sheet, address);
            var original = (string?)cell.Attribute("s") ?? "0";
            var side = column == "A" ? RowBorder.Left
                : column == "J" ? RowBorder.Right
                : RowBorder.None;
            cell.SetAttributeValue("s", GetEmptyRowStyle(styles, styleCache, borderCache, original, side));
            cell.SetAttributeValue("t", "inlineStr");
            cell.ReplaceNodes(new XElement(Main + "is", new XElement(Main + "t",
                new XAttribute(XNamespace.Xml + "space", "preserve"), "")));
        }
    }

    /// <summary>نسخهٔ سبک سلول که فقط یک ضلع کادر را نگه می‌دارد (سبک و کادر هر دو کش می‌شوند).</summary>
    private static string GetEmptyRowStyle(XDocument styles, Dictionary<string, string> styleCache,
        Dictionary<string, string> borderCache, string original, RowBorder side)
    {
        var key = original + "|" + side;
        if (styleCache.TryGetValue(key, out var cached)) return cached;
        var formats = styles.Root!.Element(Main + "cellXfs")!;
        var format = new XElement(formats.Elements().ElementAt(int.Parse(original, CultureInfo.InvariantCulture)));
        var borderId = (int?)format.Attribute("borderId") ?? 0;
        format.SetAttributeValue("borderId", GetBorderVariant(styles, borderCache, borderId, side));
        format.SetAttributeValue("applyBorder", "1");
        var style = formats.Elements().Count().ToString(CultureInfo.InvariantCulture);
        formats.Add(format);
        formats.SetAttributeValue("count", formats.Elements().Count());
        styleCache[key] = style;
        return style;
    }

    /// <summary>از کادر اصلی فقط ضلع خواسته‌شده نگه داشته می‌شود؛ بقیهٔ خطوط حذف می‌شوند.</summary>
    private static string GetBorderVariant(XDocument styles, Dictionary<string, string> cache, int borderId, RowBorder side)
    {
        var key = borderId.ToString(CultureInfo.InvariantCulture) + "|" + side;
        if (cache.TryGetValue(key, out var cached)) return cached;
        var borders = styles.Root!.Element(Main + "borders")!;
        var original = borders.Elements().ElementAt(borderId);
        var border = new XElement(Main + "border");
        foreach (var name in new[] { "left", "right", "top", "bottom", "diagonal" })
        {
            var keep = (side == RowBorder.Left && name == "left") ||
                       (side == RowBorder.Right && name == "right");
            var source = original.Element(Main + name);
            border.Add(keep && source is not null ? new XElement(source) : new XElement(Main + name));
        }

        var id = borders.Elements().Count().ToString(CultureInfo.InvariantCulture);
        borders.Add(border);
        borders.SetAttributeValue("count", borders.Elements().Count());
        cache[key] = id;
        return id;
    }

    private static XElement FindOrAddCell(XDocument sheet, string address)
    {
        var existing = sheet.Descendants(Main + "c")
            .FirstOrDefault(element => (string?)element.Attribute("r") == address);
        if (existing is not null) return existing;

        var rowNumber = int.Parse(new string(address.Where(char.IsDigit).ToArray()), CultureInfo.InvariantCulture);

        var sheetData = sheet.Root!.Element(Main + "sheetData")!;

        var row = sheetData
            .Elements(Main + "row").FirstOrDefault(element => (int?)element.Attribute("r") == rowNumber);

        if (row is null)
        {
            row = new XElement(Main + "row", new XAttribute("r", rowNumber));
            sheetData.Add(row);
        }

        var cell = new XElement(Main + "c", new XAttribute("r", address));
        row.Add(cell);
        return cell;
    }

    private static void SetRowHeight(XDocument sheet, int rowNumber, double height)
    {
        var sheetData = sheet.Root!.Element(Main + "sheetData")!;
        var row = sheetData.Elements(Main + "row")
            .FirstOrDefault(r => (int?)r.Attribute("r") == rowNumber);

        if (row is null)
        {
            row = new XElement(Main + "row", new XAttribute("r", rowNumber));
            var next = sheetData.Elements(Main + "row")
                .FirstOrDefault(r => (int)r.Attribute("r")! > rowNumber);
            if (next is null) sheetData.Add(row);
            else next.AddBeforeSelf(row);
        }

        row.SetAttributeValue("ht", height.ToString("0.##", CultureInfo.InvariantCulture));
        row.SetAttributeValue("customHeight", "1");
        // A zero-height row is hidden instead of taking a hairline of the printable area.
        if (height <= 0) row.SetAttributeValue("hidden", "1");
        else row.SetAttributeValue("hidden", null);
    }

    private static void UpdateSheetMetadata(Dictionary<string, byte[]> parts, List<string> names)
    {
        var properties = ReadXml(parts, "docProps/app.xml");
        XNamespace extended = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
        XNamespace vector = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";
        var titles = properties.Root!.Element(extended + "TitlesOfParts")!.Element(vector + "vector")!;
        titles.SetAttributeValue("size", names.Count);
        titles.ReplaceNodes(names.Select(name => new XElement(vector + "lpstr", name)));
        properties.Root.Element(extended + "HeadingPairs")!.Descendants(vector + "i4").First().Value = names.Count.ToString(CultureInfo.InvariantCulture);
        parts["docProps/app.xml"] = WriteXml(properties);
    }

    private static XDocument ReadXml(Dictionary<string, byte[]> parts, string path)
    {
        using var stream = new MemoryStream(parts[path]);
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
    }

    private static byte[] WriteXml(XDocument xml)
    {
        using var output = new MemoryStream();
        xml.Save(output, SaveOptions.DisableFormatting);
        return output.ToArray();
    }

    private static void AddContentType(XDocument types, string path, string contentType) =>
        types.Root!.Add(new XElement(types.Root.Name.Namespace + "Override",
            new XAttribute("PartName", path), new XAttribute("ContentType", contentType)));

    private static string PersianDate(DateTimeOffset date)
    {
        var local = TimeZoneInfo.ConvertTime(date, TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime;
        var calendar = new PersianCalendar();
        return PersianDigits(FormattableString.Invariant($"{calendar.GetYear(local):0000}/{calendar.GetMonth(local):00}/{calendar.GetDayOfMonth(local):00}"));
    }

    private static string PersianDigits(string value) => string.Concat(value.Select(character =>
        character is >= '0' and <= '9' ? (char)('۰' + character - '0') : character));

    private sealed record PrintRow(string Number, string Product, string Description, string Quantity,
        string ReturnDate, int FontSize, double Height);

    /// <summary>کادری که یک ردیف خالی نگه می‌دارد: فقط ضلع‌های بیرونی جدول.</summary>
    private enum RowBorder { None, Left, Right }

    private const int FirstDataRow = 9;
    private const int MaxProductCharsPerLine = 32;      // تعداد کاراکتر هر خط ستون کالا با فونت ۲۴؛ با عرض ستون‌ها تنظیم شود
    private const int MaxDescriptionCharsPerLine = 70;  // تعداد کاراکتر هر خط ستون توضیحات با فونت ۲۴؛ با آزمایش تنظیم شود
    private const double LineFactor = 1.15;   // ارتفاع هر خط نسبت به اندازه‌ی فونت
    private const double RowPadding = 25.0;
    private static readonly string[] DataColumns = ["A", "B", "D", "E", "F"];
    private static readonly string[] AllColumns = ["A", "B", "C", "D", "E", "F", "G", "H", "I", "J"];
    private static readonly int[] FontSizes = [24, 20, 16, 14, 12, 10];
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace OfficeRelations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelations = "http://schemas.openxmlformats.org/package/2006/relationships";
}