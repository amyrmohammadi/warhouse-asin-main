using System.ComponentModel.DataAnnotations;

namespace Warehouse.Infrastructure.Documents;

public sealed class LibreOfficeOptions
{
    public const string SectionName = "LibreOffice";

    [Required]
    public string ExecutablePath { get; set; } = @"C:\Program Files\LibreOffice\program\soffice.exe";

    [Range(1, 3600)]
    public int TimeoutSeconds { get; set; } = 90;

    [Range(1, 16)]
    public int MaxConcurrentConversions { get; set; } = 2;

    /// <summary>
    /// Root of the per-conversion job directories. The default lives beside the application files
    /// (App_Data) instead of the launching account's %TEMP%, because a hosted account often cannot
    /// write another user's temporary directory. A relative value is resolved against the content
    /// root (the folder holding appsettings.json), falling back to the application base directory.
    /// </summary>
    public string TempRootPath { get; set; } = DefaultTempRootPath;

    public static string DefaultTempRootPath => Path.Combine("App_Data", "ExcelToPdf");

    /// <summary>Absolute path of <see cref="TempRootPath"/>; a relative value is rooted in the application directory.</summary>
    public string ResolveTempRootPath(string? baseDirectory = null) =>
        Path.IsPathFullyQualified(TempRootPath)
            ? TempRootPath
            : Path.GetFullPath(Path.Combine(baseDirectory ?? AppContext.BaseDirectory, TempRootPath));

    [Range(1, 512)]
    public int MaxInputSizeMegabytes { get; set; } = 50;

    [Range(1, 1024)]
    public int MaxOutputSizeMegabytes { get; set; } = 100;

    [Range(1, 2048)]
    public int MaxUncompressedSizeMegabytes { get; set; } = 256;

    [Range(1, 100000)]
    public int MaxArchiveEntries { get; set; } = 10000;

    [Range(1, 10000)]
    public int MaxCompressionRatio { get; set; } = 1000;

    [Range(1, 168)]
    public int StaleDirectoryAgeHours { get; set; } = 24;
}
