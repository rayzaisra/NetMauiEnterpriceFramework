using ClosedXML.Excel;
using Microsoft.Extensions.Options;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.Dynamic;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Enums;
using __PROJECT__.Infrastructure.Options;

namespace __PROJECT__.Api.Services;

public class ExcelExportJob
{
    private readonly IDynamicEngineService _dynamicEngine;
    private readonly INotificationService _notificationService;
    private readonly IErrorLogService _errorLog;
    private readonly IExportJobService _exportJobs;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<ExcelExportJob> _logger;
    private readonly int _maxExportRows;

    public ExcelExportJob(
        IDynamicEngineService dynamicEngine,
        INotificationService notificationService,
        IErrorLogService errorLog,
        IExportJobService exportJobs,
        IWebHostEnvironment environment,
        IOptions<ExportOptions> options,
        ILogger<ExcelExportJob> logger)
    {
        _dynamicEngine = dynamicEngine;
        _notificationService = notificationService;
        _errorLog = errorLog;
        _exportJobs = exportJobs;
        _environment = environment;
        _logger = logger;
        _maxExportRows = options.Value.EffectiveMaxExportRows;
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
            WriteWorkbook(fileName, columns, rows);
            await _exportJobs.MarkCompletedAsync(jobId);
            await NotifyReadyAsync(
                userId,
                $"Report {reportId} is ready to download.",
                fileName,
                jobId);
        }
        catch (Exception ex)
        {
            await _exportJobs.MarkFailedAsync(jobId);
            _logger.LogError(ex, "Report export failed for {ReportId}", reportId);
            await _errorLog.LogAsync("ExportReport", "ERROR", ex, userId);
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
            WriteWorkbook(fileName, columns, rows);
            await _exportJobs.MarkCompletedAsync(jobId);
            await NotifyReadyAsync(
                userId,
                $"Screen {screenId} is ready to download.",
                fileName,
                jobId);
        }
        catch (Exception ex)
        {
            await _exportJobs.MarkFailedAsync(jobId);
            _logger.LogError(ex, "Screen export failed for {ScreenId}", screenId);
            await _errorLog.LogAsync("ExportScreen", "ERROR", ex, userId);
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

    private void WriteWorkbook(
        string fileName,
        List<string> columns,
        List<Dictionary<string, object>> rows)
    {
        var exportColumns = columns
            .Where(column => !ExportSanitizer.IsSensitiveColumn(column))
            .ToList();

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Data");

        for (var column = 0; column < exportColumns.Count; column++)
        {
            var cell = sheet.Cell(1, column + 1);
            cell.Value = ExportSanitizer.SanitizeFormula(exportColumns[column]);
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F0FE");
        }

        for (var row = 0; row < rows.Count; row++)
        {
            for (var column = 0; column < exportColumns.Count; column++)
            {
                var value = rows[row].GetValueOrDefault(exportColumns[column]);
                sheet.Cell(row + 2, column + 1).Value = ExportSanitizer.SanitizeExcelValue(value);
            }
        }

        sheet.SheetView.FreezeRows(1);
        sheet.Columns().AdjustToContents();

        var exportsPath = Path.Combine(_environment.ContentRootPath, "exports");
        Directory.CreateDirectory(exportsPath);
        var finalPath = Path.Combine(exportsPath, fileName);
        var temporaryPath = finalPath + ".tmp.xlsx";
        try
        {
            workbook.SaveAs(temporaryPath);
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

    private async Task NotifyReadyAsync(string userId, string message, string fileName, Guid jobId)
    {
        try
        {
            await _notificationService.CreateAsync(
                userId,
                "Export ready",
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
