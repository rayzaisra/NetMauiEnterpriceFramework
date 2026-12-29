using __PROJECT__.Application.DTOs.Dynamic;
using __PROJECT__.Application.DTOs.General;

namespace __PROJECT__.Application.Interfaces;

public interface IDynamicEngineService
{
    Task<DynamicScreenDto?> GetScreenAsync(string screenId, CancellationToken cancellationToken = default);
    Task<bool> CanAccessScreenAsync(string screenId, CancellationToken cancellationToken = default);
    Task<DynamicLoadResultDto> LoadScreenAsync(string screenId, DynamicLoadRequestDto request, CancellationToken cancellationToken = default);
    Task<DynamicLoadResultDto> LoadScreenAsUserAsync(string screenId, DynamicLoadRequestDto request, string userId, CancellationToken cancellationToken = default);
    Task<List<DynamicOptionDto>> GetOptionsAsync(string screenId, string fieldId, CancellationToken cancellationToken = default);
    Task<Dictionary<string, object?>?> GetChildDetailAsync(string screenId, string key, CancellationToken cancellationToken = default);
    Task<BaseGeneralResponse> SaveChildAsync(string screenId, DynamicMutationRequestDto request, string? idempotencyKey = null, CancellationToken cancellationToken = default);
    Task<BaseGeneralResponse> ProcessAsync(string screenId, DynamicMutationRequestDto request, string? idempotencyKey = null, CancellationToken cancellationToken = default);
    Task<BaseGeneralResponse> DeleteAsync(string screenId, DynamicMutationRequestDto request, string? idempotencyKey = null, CancellationToken cancellationToken = default);
    Task<BaseGeneralResponse> ImportExcelAsync(string screenId, Stream stream, string fileName, string? idempotencyKey = null, CancellationToken cancellationToken = default);
    Task<DynamicExportResultDto> ExportTxtAsync(string screenId, DynamicLoadRequestDto request, CancellationToken cancellationToken = default);

    Task<DynamicReportDto?> GetReportAsync(string reportId, CancellationToken cancellationToken = default);
    Task<DynamicLoadResultDto> LoadReportAsync(string reportId, DynamicLoadRequestDto request, CancellationToken cancellationToken = default);
    Task<DynamicLoadResultDto> LoadReportAsUserAsync(string reportId, DynamicLoadRequestDto request, string userId, CancellationToken cancellationToken = default);
}
