using System.Globalization;
using System.Numerics;

namespace Warehouse.Application.Features.Inventory.DepartmentDocuments;

/// <summary>
/// تولید خودکار شمارهٔ سند برای تحویل به واحد و برگشت از واحد، هم‌شکل با شمارهٔ خروج کالا
/// (پیشوند «99/» و پسوند عددی ۵ رقمی). رقم‌های فارسی/عربی در پسوندهای قبلی هم شناسایی می‌شوند.
/// </summary>
internal static class NextDepartmentDocumentNumber
{
    private const string Prefix = "99/";
    private static readonly string[] Prefixes = [Prefix, "۹۹/", "٩٩/"];

    public static string Compute(IReadOnlyCollection<string> numbers)
    {
        var maximum = BigInteger.Zero;
        foreach (var number in numbers)
        {
            var trimmed = number.Trim();
            if (!Prefixes.Any(prefix => trimmed.StartsWith(prefix, StringComparison.Ordinal))) continue;
            var suffix = string.Concat(trimmed[3..].Select(character => character switch
            {
                >= '۰' and <= '۹' => (char)('0' + character - '۰'),
                >= '٠' and <= '٩' => (char)('0' + character - '٠'),
                _ => character
            }));
            if (!BigInteger.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) continue;
            if (value > maximum) maximum = value;
        }

        return Prefix + (maximum + 1).ToString(CultureInfo.InvariantCulture).PadLeft(5, '0');
    }
}
