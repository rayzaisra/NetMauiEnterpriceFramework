using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.DTOs.Parameter;

namespace __PROJECT__.Application.Interfaces;

public interface IParameterEngineService
{
    Task<List<ParameterCardDto>> GetCardsAsync(CancellationToken cancellationToken = default);
    Task<List<ParameterFieldDto>> GetFieldsAsync(string tableName, CancellationToken cancellationToken = default);
    Task<Dictionary<string, List<DropdownItemDto>>> GetOptionsAsync(string tableName, CancellationToken cancellationToken = default);
    Task<GeneralListResponseDto<ParameterApprovalRowDto>> GetApprovalRowsAsync(string tableName, DataTableRequestDto request, CancellationToken cancellationToken = default);
    Task<ParameterListResponseDto> GetListAsync(string tableName, DataTableRequestDto request, CancellationToken cancellationToken = default);
    Task<Dictionary<string, string>?> GetAsync(string tableName, string? key, CancellationToken cancellationToken = default);
    Task<BaseGeneralResponse> SaveAsync(ParameterSaveRequestDto request, CancellationToken cancellationToken = default);
    Task<BaseGeneralResponse> DeleteAsync(string tableName, string? key, CancellationToken cancellationToken = default);
    Task<GeneralListResponseDto<ParameterPendingListItemDto>> GetPendingAsync(ParameterPendingRequestDto request, CancellationToken cancellationToken = default);
    Task<BaseGeneralResponse> ApproveAsync(Guid id, CancellationToken cancellationToken = default);
    Task<BaseGeneralResponse> RejectAsync(Guid id, CancellationToken cancellationToken = default);
}
