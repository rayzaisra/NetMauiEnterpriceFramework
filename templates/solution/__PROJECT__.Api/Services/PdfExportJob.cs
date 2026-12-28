using System.Globalization;

using Microsoft.Extensions.Options;

using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.Dynamic;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Enums;
using __PROJECT__.Infrastructure.Options;

namespace __PROJECT__.Api.Services;

public class PdfExportJob
{
    private readonly IDynamicEngineService _dynamicEngine;
    private readonly INotificationService _notificationService;
    private readonly IErrorLogService _errorLog;
    private readonly IExportJobService _exportJobs;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<PdfExportJob> _logger;
    private readonly int _maxExportRows;

    public PdfExportJob(
        IDynamicEngineService dynamicEngine,
        INotificationService notificationService,
        IErrorLogService errorLog,
        IExportJobService exportJobs,
        IWebHostEnvironment environment,
        IOptions<ExportOptions> options,
        ILogger<PdfExportJob> logger)
    {
        _dynamicEngine = dynamicEngine;
        _notificationService = notificationService;
        _errorLog = errorLog;
        _exportJobs = exportJobs;
        _environment = environment;
        _logger = logger;
        _maxExportRows = Math.Min(options.Value.EffectiveMaxExportRows, 5000);
    }

    public async Task ExportReportAsync(string reportId, DynamicLoadRequestDto request, string userId, Guid jobId, string fileName)
    {
        if (!await _exportJobs.TryMarkProcessingAsync(jobId))
        {
            return;
        }

        try
        {
            var (columns, rows) = await LoadReportRowsAsync(reportId, request, userId, _maxExportRows);
            WritePdf(fileName, reportId, columns, rows);
            await _exportJobs.MarkCompletedAsync(jobId);
            await NotifyReadyAsync(
                userId,
                $"Report {reportId} PDF is ready to download.",
                fileName,
                jobId);
        }
        catch (Exception ex)
        {
            await _exportJobs.MarkFailedAsync(jobId);
            _logger.LogError(ex, "Report PDF export failed for {ReportId}", reportId);
            await _errorLog.LogAsync("ExportPdfReport", "ERROR", ex, userId);
        }
    }

    public async Task ExportScreenAsync(string screenId, DynamicLoadRequestDto request, string userId, Guid jobId, string fileName)
    {
        if (!await _exportJobs.TryMarkProcessingAsync(jobId))
        {
            return;
        }

        try
        {
            var (columns, rows) = await LoadScreenRowsAsync(screenId, request, userId, _maxExportRows);
            WritePdf(fileName, screenId, columns, rows);
            await _exportJobs.MarkCompletedAsync(jobId);
            await NotifyReadyAsync(
                userId,
                $"Screen {screenId} PDF is ready to download.",
                fileName,
                jobId);
        }
        catch (Exception ex)
        {
            await _exportJobs.MarkFailedAsync(jobId);
            _logger.LogError(ex, "Screen PDF export failed for {ScreenId}", screenId);
            await _errorLog.LogAsync("ExportPdfScreen", "ERROR", ex, userId);
        }
    }

    private async Task<(List<string> Columns, List<Dictionary<string, object>> Rows)> LoadReportRowsAsync(
        string reportId,
        DynamicLoadRequestDto request,
        string userId,
        int maxRows)
    {
        var rows = new List<Dictionary<string, object>>();
        var columns = new List<string>();
        var page = 1;

        while (true)
        {
            request.PageNumber = page;
            request.PageSize = 200;
            var result = await _dynamicEngine.LoadReportAsUserAsync(reportId, request, userId);
            if (result.TotalCount > maxRows)
            {
                throw new InvalidOperationException(
                    $"Export exceeds the maximum of {maxRows} rows.");
            }

            columns = result.Columns;
            rows.AddRange(result.Rows);
            if (rows.Count > maxRows)
            {
                throw new InvalidOperationException(
                    $"Export exceeds the maximum of {maxRows} rows.");
            }

            if (rows.Count >= result.TotalCount || result.Rows.Count == 0)
            {
                break;
            }

            page++;
        }

        return (columns, rows);
    }

    private async Task<(List<string> Columns, List<Dictionary<string, object>> Rows)> LoadScreenRowsAsync(
        string screenId,
        DynamicLoadRequestDto request,
        string userId,
        int maxRows)
    {
        var rows = new List<Dictionary<string, object>>();
        var columns = new List<string>();
        var page = 1;

        while (true)
        {
            request.PageNumber = page;
            request.PageSize = 200;
            var result = await _dynamicEngine.LoadScreenAsUserAsync(screenId, request, userId);
            if (result.TotalCount > maxRows)
            {
                throw new InvalidOperationException(
                    $"Export exceeds the maximum of {maxRows} rows.");
            }

            columns = result.Columns;
            rows.AddRange(result.Rows);
            if (rows.Count > maxRows)
            {
                throw new InvalidOperationException(
                    $"Export exceeds the maximum of {maxRows} rows.");
            }

            if (rows.Count >= result.TotalCount || result.Rows.Count == 0)
            {
                break;
            }

            page++;
        }

        return (columns, rows);
    }

    private void WritePdf(
        string fileName,
        string title,
        List<string> columns,
        List<Dictionary<string, object>> rows)
    {
        var exportColumns = columns
            .Where(column => !ExportSanitizer.IsSensitiveColumn(column))
            .ToList();

        var exportsPath = Path.Combine(_environment.ContentRootPath, "exports");
        Directory.CreateDirectory(exportsPath);
        var finalPath = Path.Combine(exportsPath, fileName);
        var temporaryPath = finalPath + ".tmp.pdf";
        var pageSize = exportColumns.Count > 18 ? PageSizes.A3.Landscape() : PageSizes.A4.Landscape();
        var fontSize = exportColumns.Count switch
        {
            <= 6 => 8f,
            <= 10 => 7f,
            <= 15 => 6f,
            <= 20 => 5f,
            _ => 4.5f,
        };

        try
        {
            Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(pageSize);
                    page.Margin(20);
                    page.DefaultTextStyle(style => style.FontSize(fontSize));

                    page.Header().Column(header =>
                    {
                        header.Item().Text(title).FontSize(16).SemiBold();
                        header.Item().Text($"{rows.Count} row(s) - generated {DateTime.Now:yyyy-MM-dd HH:mm}")
                            .FontSize(8)
                            .FontColor(Colors.Grey.Darken1);
                    });

                    page.Content().PaddingVertical(8).Table(table =>
                    {
                        table.ColumnsDefinition(columnsDefinition =>
                        {
                            foreach (var _ in exportColumns)
                            {
                                columnsDefinition.RelativeColumn();
                            }
                        });

                        table.Header(header =>
                        {
                            foreach (var column in exportColumns)
                            {
                                header.Cell()
                                    .Background(Colors.Grey.Lighten3)
                                    .Padding(3)
                                    .Text(column)
                                    .SemiBold();
                            }
                        });

                        foreach (var row in rows)
                        {
                            foreach (var column in exportColumns)
                            {
                                table.Cell()
                                    .BorderBottom(0.5f)
                                    .BorderColor(Colors.Grey.Lighten2)
                                    .Padding(3)
                                    .Text(FormatValue(row.GetValueOrDefault(column)));
                            }
                        }
                    });

                    page.Footer().AlignRight().Text(text =>
                    {
                        text.CurrentPageNumber();
                        text.Span(" / ");
                        text.TotalPages();
                    });
                });
            }).GeneratePdf(temporaryPath);

            System.IO.File.Move(temporaryPath, finalPath, overwrite: true);
        }
        catch
        {
            if (System.IO.File.Exists(temporaryPath))
            {
                System.IO.File.Delete(temporaryPath);
            }

            throw;
        }
    }

    private static string FormatValue(object? value) => value switch
    {
        null => string.Empty,
        bool boolean => boolean ? "Yes" : "No",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
        _ => value.ToString() ?? string.Empty,
    };

    private async Task NotifyReadyAsync(string userId, string message, string fileName, Guid jobId)
    {
        try
        {
            await _notificationService.CreateAsync(
                userId,
                "PDF export ready",
                message,
                $"/api/export/download/{fileName}",
                NotificationTypeIds.Export);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Notification failed for export job {JobId}.", jobId);
            await _errorLog.LogAsync("ExportNotification", "ERROR", ex, userId);
        }
    }
}
