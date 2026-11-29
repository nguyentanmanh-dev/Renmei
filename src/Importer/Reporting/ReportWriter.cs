using System.Text.Json;
using Importer.Models;

namespace Importer.Reporting;

public static class ReportWriter
{
    private static readonly JsonSerializerOptions IndentedJson = new()
    {
        WriteIndented = true
    };

    public static async Task SaveReportAsync(ImportReportSummary summary, string outputFilePath)
    {
        ArgumentNullException.ThrowIfNull(summary);

        var json = JsonSerializer.Serialize(summary, IndentedJson);
        var dir = Path.GetDirectoryName(outputFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await File.WriteAllTextAsync(outputFilePath, json);
        PrintSummary(summary, outputFilePath);
    }

    public static void PrintSummary(ImportReportSummary summary, string? outputFilePath = null)
    {
        ArgumentNullException.ThrowIfNull(summary);

        Console.WriteLine($"IMPORT REPORT SUMMARY [{summary.ExecutedAt:yyyy-MM-dd HH:mm:ss}]");
        Console.WriteLine($"Total Rows Processed : {summary.TotalRows}");
        Console.WriteLine($"Inserted Rows        : {summary.InsertedRows}");
        Console.WriteLine($"Skipped Duplicates   : {summary.SkippedDuplicates}");
        Console.WriteLine($"Rejected Rows        : {summary.RejectedRows}");
        Console.WriteLine("Status Breakdown:");
        foreach (var (status, count) in summary.StatusCounts)
        {
            Console.WriteLine($"  - {status,-10}: {count}");
        }

        if (!string.IsNullOrWhiteSpace(outputFilePath))
        {
            Console.WriteLine($"\nReport File: {outputFilePath}");
        }
    }
}
