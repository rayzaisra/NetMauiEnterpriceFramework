using Microsoft.JSInterop;

using __PROJECT__.Application.DTOs.Dynamic;
using __PROJECT__.Application.DTOs.Export;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Shared.Utils;

namespace __PROJECT__.Shared.Services;

public class ExportApiService
{
    private readonly ApiService _api;
    private readonly IJSRuntime _js;

    public ExportApiService(ApiService api, IJSRuntime js)
    {
        _api = api;
        _js = js;
    }

    public Task<ExportQueueResultDto?> QueueReportAsync(string reportId, DynamicLoadRequestDto request)
        => _api.PostFromJsonAsync<DynamicLoadRequestDto, ExportQueueResultDto>(
            $"api/export/report/{Uri.EscapeDataString(reportId)}", request);

    public Task<ExportQueueResultDto?> QueueScreenAsync(string screenId, DynamicLoadRequestDto request)
        => _api.PostFromJsonAsync<DynamicLoadRequestDto, ExportQueueResultDto>(
            $"api/export/screen/{Uri.EscapeDataString(screenId)}", request);

    public Task<ExportQueueResultDto?> QueuePdfReportAsync(string reportId, DynamicLoadRequestDto request)
        => _api.PostFromJsonAsync<DynamicLoadRequestDto, ExportQueueResultDto>(
            $"api/export/pdf/report/{Uri.EscapeDataString(reportId)}", request);

    public Task<ExportQueueResultDto?> QueuePdfScreenAsync(string screenId, DynamicLoadRequestDto request)
        => _api.PostFromJsonAsync<DynamicLoadRequestDto, ExportQueueResultDto>(
            $"api/export/pdf/screen/{Uri.EscapeDataString(screenId)}", request);

    public async Task<bool> ExportManagementAsync(string endpoint, string? search, string? tableName = null)
    {
        if (string.IsNullOrWhiteSpace(_api.ApiBaseAddress))
        {
            return false;
        }

        var url = string.IsNullOrWhiteSpace(tableName)
            ? endpoint
            : $"{endpoint}/{Uri.EscapeDataString(tableName)}";

        var queued = await _api.PostFromJsonAsync<DataTableRequestDto, ExportQueueResultDto>(
            url,
            new DataTableRequestDto { SearchTerm = search });

        if (queued == null || string.IsNullOrWhiteSpace(queued.JobId))
        {
            return false;
        }

        for (var attempt = 0; attempt < 60; attempt++)
        {
            var status = await _api.GetFromJsonAsync<ExportStatusDto>(
                $"api/export/status/{Uri.EscapeDataString(queued.JobId)}",
                unwrap: true);

            if (status?.Ready == true)
            {
                return await DownloadApiFileAsync(
                    $"api/export/download-export/{Uri.EscapeDataString(queued.JobId)}",
                    status.FileName ?? queued.FileName);
            }

            await Task.Delay(500);
        }

        return false;
    }

    public async Task<bool> ExportTxtAsync(
        string screenId,
        string? search,
        string? sortColumn,
        string? sortDirection)
    {
        var query = new List<string>
        {
            $"searchTerm={Uri.EscapeDataString(search ?? string.Empty)}",
            $"sortColumn={Uri.EscapeDataString(sortColumn ?? string.Empty)}",
            $"sortDirection={Uri.EscapeDataString(sortDirection ?? string.Empty)}",
        };

        var url = $"api/dynamic/screen/{Uri.EscapeDataString(screenId)}/export-txt?{string.Join("&", query)}";
        return await DownloadApiFileAsync(url, $"screen_{screenId}.txt");
    }

    public Task<bool> DownloadFromNotificationHrefAsync(string? href)
    {
        if (!NotificationHrefValidator.IsExportDownloadPath(href))
        {
            return Task.FromResult(false);
        }

        return DownloadApiFileAsync(href!.Trim().TrimStart('/'), null);
    }

    private async Task<bool> DownloadApiFileAsync(string relativeUrl, string? fallbackFileName)
    {
        try
        {
            using var response = await _api.GetAsync(relativeUrl);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync();
            if (bytes.Length == 0)
            {
                return false;
            }

            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            var fileName = ResolveFileName(response, relativeUrl, fallbackFileName);
            await _js.InvokeVoidAsync(
                "ryzcoreDownload.saveBase64",
                fileName,
                contentType,
                Convert.ToBase64String(bytes));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveFileName(HttpResponseMessage response, string relativeUrl, string? fallbackFileName)
    {
        var contentDisposition = response.Content.Headers.ContentDisposition;
        var headerName = contentDisposition?.FileNameStar ?? contentDisposition?.FileName;
        var candidate = !string.IsNullOrWhiteSpace(headerName) ? headerName.Trim().Trim('"') : fallbackFileName;

        if (string.IsNullOrWhiteSpace(candidate))
        {
            var path = relativeUrl.Split('?', '#')[0];
            var lastSegment = path[(path.LastIndexOf('/') + 1)..];
            candidate = Uri.UnescapeDataString(lastSegment);
        }

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return "download.bin";
        }

        candidate = candidate.Replace('\\', '/');
        var fileName = Path.GetFileName(candidate);
        return string.IsNullOrWhiteSpace(fileName) ? "download.bin" : fileName;
    }
}
