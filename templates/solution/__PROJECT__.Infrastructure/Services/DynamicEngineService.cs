using System.Data;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.Dynamic;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;
using __PROJECT__.Infrastructure.Data;
using __PROJECT__.Infrastructure.Dynamic;
using __PROJECT__.Infrastructure.Options;

namespace __PROJECT__.Infrastructure.Services;

public class DynamicEngineService : IDynamicEngineService
{
    private const int MaxOptions = 500;
    private const int MaxPageNumber = 1000;
    private const int MaxSearchLength = 200;
    private const int MaxImportRows = 5000;
    private const int MaxImportBytes = 10 * 1024 * 1024;
    private const int MaxDecompressedBytes = 100 * 1024 * 1024;
    private const int MaxImportEntries = 1000;
    private const int IdempotencyWaitAttempts = 20;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly __PROJECT__DbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IErrorLogService _errorLog;
    private readonly IUnitOfWork _unitOfWork;
    private readonly int _commandTimeoutSeconds;
    private readonly int _maxExportRows;

    public DynamicEngineService(
        __PROJECT__DbContext context,
        ICurrentUserService currentUser,
        IErrorLogService errorLog,
        IUnitOfWork unitOfWork,
        IOptions<DynamicOptions> dynamicOptions,
        IOptions<ExportOptions> exportOptions)
    {
        _context = context;
        _currentUser = currentUser;
        _errorLog = errorLog;
        _unitOfWork = unitOfWork;
        _commandTimeoutSeconds = dynamicOptions.Value.EffectiveCommandTimeoutSeconds;
        _maxExportRows = exportOptions.Value.EffectiveMaxExportRows;
    }

    private Task LogErrorAsync(Exception exception)
        => _errorLog.LogAsync("DynamicEngine", "ERROR", exception);

    private static string RequireSearchTerm(DynamicLoadRequestDto? request)
    {
        var search = request?.SearchTerm?.Trim();
        if (search is { Length: > MaxSearchLength })
        {
            throw new InvalidOperationException($"Search term must be {MaxSearchLength} characters or fewer.");
        }

        if (request != null)
        {
            request.SearchTerm = search;
        }

        return search ?? string.Empty;
    }

    private static void ValidateLoadRequest(DynamicLoadRequestDto? request)
    {
        RequireSearchTerm(request);
        if (request != null && InputValidation.ValidateDictionary(request.Filters) != null)
        {
            throw new InvalidOperationException("Invalid filters.");
        }
    }

    private static string ComputeSha256(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string ComputeMutationHash(string action, string screenId, DynamicMutationRequestDto request)
    {
        var builder = new StringBuilder();
        builder.Append(action).Append('|').Append(screenId).Append('|').Append(request.Key ?? string.Empty);
        if (request.Values != null)
        {
            foreach (var pair in request.Values.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
            {
                builder.Append('|').Append(pair.Key).Append('=').Append(pair.Value ?? string.Empty);
            }
        }

        return ComputeSha256(builder.ToString());
    }

    private async Task<BaseGeneralResponse> ExecuteIdempotentMutationAsync(
        string path,
        string? idempotencyKey,
        string requestHash,
        CancellationToken cancellationToken,
        Func<Task<BaseGeneralResponse>> operation)
    {
        var key = idempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            return await operation();
        }

        if (key.Length > 128 || key.Any(char.IsControl))
        {
            return Fail("Idempotency-Key is invalid.");
        }

        var userId = _currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Fail("Authentication required.");
        }

        var normalizedPath = path.Length > 400 ? path[..400] : path;
        const string method = "POST";
        var now = DateTime.Now;
        Guid? reservationId = null;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var existing = await _unitOfWork.IdempotencyKeys.GetAsync(userId, method, normalizedPath, key, cancellationToken);
            if (existing != null && existing.expires_date != null && existing.expires_date <= now)
            {
                await _unitOfWork.IdempotencyKeys.DeleteAsync(existing.id, cancellationToken);
                existing = null;
            }

            if (existing != null)
            {
                if (!string.Equals(existing.request_hash, requestHash, StringComparison.Ordinal))
                {
                    return Fail("Idempotency-Key was already used with a different request.");
                }

                if (!string.IsNullOrEmpty(existing.response_body))
                {
                    return DeserializeCachedResponse(existing.response_body);
                }

                for (var wait = 0; wait < IdempotencyWaitAttempts; wait++)
                {
                    await Task.Delay(100, cancellationToken);
                    var updated = await _unitOfWork.IdempotencyKeys.GetAsync(userId, method, normalizedPath, key, cancellationToken);
                    if (updated == null)
                    {
                        break;
                    }

                    if (!string.IsNullOrEmpty(updated.response_body))
                    {
                        return DeserializeCachedResponse(updated.response_body);
                    }
                }

                return Fail("A request with this Idempotency-Key is still being processed.");
            }

            var row = new tb_idempotency_key
            {
                id = Guid.NewGuid(),
                user_id = userId,
                method = method,
                path = normalizedPath,
                key = key,
                request_hash = requestHash,
                status_code = 0,
                response_body = null,
                created_date = now,
                expires_date = now.AddHours(24),
            };
            if (await _unitOfWork.IdempotencyKeys.TryInsertAsync(row, cancellationToken))
            {
                reservationId = row.id;
                break;
            }
        }

        if (reservationId == null)
        {
            return Fail("A request with this Idempotency-Key is still being processed.");
        }

        try
        {
            var result = await operation();
            var body = JsonSerializer.Serialize(result, JsonOptions);
            await _unitOfWork.IdempotencyKeys.TryUpdateResponseAsync(
                reservationId.Value,
                result.Success ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest,
                body,
                cancellationToken);
            return result;
        }
        catch
        {
            await _unitOfWork.IdempotencyKeys.DeleteAsync(reservationId.Value, cancellationToken);
            throw;
        }
    }

    private static BaseGeneralResponse DeserializeCachedResponse(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<BaseGeneralResponse>(body, JsonOptions)
                   ?? Fail("Cached response could not be read.");
        }
        catch (JsonException)
        {
            return Fail("Cached response could not be read.");
        }
    }

    private static string EscapeLike(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal);

    private static async Task<byte[]?> ReadLimitedBytesAsync(Stream stream, int maxBytes, CancellationToken cancellationToken = default)
    {
        if (stream.CanSeek && stream.Length - stream.Position > maxBytes)
        {
            return null;
        }

        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        var total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    private static string? ValidateWorkbookContainer(byte[] bytes)
    {
        if (bytes.Length < 4
            || bytes[0] != 0x50
            || bytes[1] != 0x4B
            || bytes[2] != 0x03
            || bytes[3] != 0x04)
        {
            return "Invalid Excel file.";
        }

        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read, leaveOpen: false);
            if (archive.Entries.Count > MaxImportEntries)
            {
                return "Invalid Excel file.";
            }

            long totalUncompressed = 0;
            var hasWorkbook = false;
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.Replace('\\', '/').Equals("xl/workbook.xml", StringComparison.OrdinalIgnoreCase))
                {
                    hasWorkbook = true;
                }

                totalUncompressed += entry.Length;
                if (totalUncompressed > MaxDecompressedBytes)
                {
                    return "Invalid Excel file.";
                }
            }

            return hasWorkbook ? null : "Invalid Excel file.";
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            return "Invalid Excel file.";
        }
    }

    public async Task<DynamicScreenDto?> GetScreenAsync(string screenId, CancellationToken cancellationToken = default)
    {
        if (!await CanAccessScreenAsync(screenId, cancellationToken))
        {
            return null;
        }

        var screen = await _context.tb_screen_menu
            .FirstOrDefaultAsync(e => e.id == screenId
                                      && e.isActive != false
                                      && e.isDeleted != true
                                      && e.statusApproval == Const.StatusApproval.APPROVED, cancellationToken);
        if (screen == null)
        {
            return null;
        }

        return new DynamicScreenDto
        {
            ScreenId = screen.id,
            Description = screen.description,
            Fields = FieldFilterParser.Parse(screen.field_filter),
            HasButtonLoad = screen.has_button_load == true,
            HasButtonProcess = screen.has_button_process == true,
            HasButtonGenerateTxt = screen.has_button_generate_txt == true,
            HasButtonExportExcel = screen.has_button_export_excel == true,
            HasButtonAdd = screen.has_button_add == true,
            HasButtonDelete = screen.has_button_delete == true,
            HasActionRow = screen.has_action_row == true,
            HasButtonImportExcel = screen.has_button_import_excel == true,
            ScreenMenuChildId = screen.screen_menu_child_id,
            Child = await GetChildAsync(screen.screen_menu_child_id, cancellationToken),
        };
    }

    private async Task<DynamicChildDto?> GetChildAsync(string? childId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(childId))
        {
            return null;
        }

        var child = await _context.tb_screen_menu_child
            .FirstOrDefaultAsync(e => e.screen_menu_child_id == childId && e.isDeleted != true, cancellationToken);
        return child == null
            ? null
            : new DynamicChildDto
            {
                ScreenMenuChildId = child.screen_menu_child_id,
                Type = child.type,
                UrlAction = child.url_action,
                UrlActionParam = child.url_action_param,
                ModalFields = FieldFilterParser.Parse(child.modal_field),
                HasModalDetail = !string.IsNullOrWhiteSpace(child.modal_detail_field_query),
                HasModalSave = !string.IsNullOrWhiteSpace(child.modal_save_process_query),
            };
    }

    public async Task<Dictionary<string, object?>?> GetChildDetailAsync(string screenId, string key, CancellationToken cancellationToken = default)
    {
        var screen = await _context.tb_screen_menu
            .FirstOrDefaultAsync(e => e.id == screenId && e.isDeleted != true, cancellationToken)
            ?? throw new InvalidOperationException("Screen menu not found.");
        var child = await _context.tb_screen_menu_child
            .FirstOrDefaultAsync(e => e.screen_menu_child_id == screen.screen_menu_child_id && e.isDeleted != true, cancellationToken)
            ?? throw new InvalidOperationException("Child screen not found.");
        if (string.IsNullOrWhiteSpace(child.modal_detail_field_query))
        {
            return null;
        }

        var fields = FieldFilterParser.Parse(child.modal_field);
        var tokens = FieldFilterParser.ParseParams(child.modal_detail_field_query_param);
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (tokens.Count > 0)
        {
            values[tokens[0].Tag] = key;
        }
        else if (fields.Count > 0)
        {
            values[fields[0].Id] = key;
        }

        var rows = await ExecuteRowsAsync(
            child.modal_detail_field_query,
            child.modal_detail_field_query_param,
            fields,
            values,
            maxRows: 1,
            throwOnLimit: false,
            cancellationToken: cancellationToken);
        return rows.FirstOrDefault();
    }

    public Task<BaseGeneralResponse> SaveChildAsync(
        string screenId,
        DynamicMutationRequestDto request,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
        => ExecuteIdempotentMutationAsync(
            $"/api/dynamic/screen/{screenId}/child/save",
            idempotencyKey,
            ComputeMutationHash("child/save", screenId, request),
            cancellationToken,
            async () =>
            {
                var valuesError = InputValidation.ValidateDictionary(request.Values);
                if (valuesError != null)
                {
                    return Fail("Invalid request values.");
                }

                var screen = await _context.tb_screen_menu
                    .FirstOrDefaultAsync(e => e.id == screenId && e.isDeleted != true, cancellationToken)
                    ?? throw new InvalidOperationException("Screen menu not found.");
                var child = await _context.tb_screen_menu_child
                    .FirstOrDefaultAsync(e => e.screen_menu_child_id == screen.screen_menu_child_id && e.isDeleted != true, cancellationToken)
                    ?? throw new InvalidOperationException("Child screen not found.");
                if (string.IsNullOrWhiteSpace(child.modal_save_process_query))
                {
                    return Fail("Child save query is not configured.");
                }

                return await ExecuteMutationAsync(
                    child.modal_save_process_query,
                    child.modal_save_process_query_param,
                    FieldFilterParser.Parse(child.modal_field),
                    request.Values,
                    cancellationToken);
            });

    public Task<BaseGeneralResponse> ProcessAsync(
        string screenId,
        DynamicMutationRequestDto request,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
        => ExecuteIdempotentMutationAsync(
            $"/api/dynamic/screen/{screenId}/process",
            idempotencyKey,
            ComputeMutationHash("process", screenId, request),
            cancellationToken,
            async () =>
            {
                var valuesError = InputValidation.ValidateDictionary(request.Values);
                if (valuesError != null)
                {
                    return Fail("Invalid request values.");
                }

                var screen = await _context.tb_screen_menu
                    .FirstOrDefaultAsync(e => e.id == screenId && e.isDeleted != true, cancellationToken)
                    ?? throw new InvalidOperationException("Screen menu not found.");
                if (string.IsNullOrWhiteSpace(screen.query_process))
                {
                    return Fail("Process query is not configured.");
                }

                return await ExecuteMutationAsync(
                    screen.query_process,
                    screen.query_process_param,
                    FieldFilterParser.Parse(screen.field_filter),
                    request.Values,
                    cancellationToken);
            });

    public Task<BaseGeneralResponse> DeleteAsync(
        string screenId,
        DynamicMutationRequestDto request,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
        => ExecuteIdempotentMutationAsync(
            $"/api/dynamic/screen/{screenId}/delete",
            idempotencyKey,
            ComputeMutationHash("delete", screenId, request),
            cancellationToken,
            async () =>
            {
                var valuesError = InputValidation.ValidateDictionary(request.Values);
                if (valuesError != null)
                {
                    return Fail("Invalid request values.");
                }

                var screen = await _context.tb_screen_menu
                    .FirstOrDefaultAsync(e => e.id == screenId && e.isDeleted != true, cancellationToken)
                    ?? throw new InvalidOperationException("Screen menu not found.");
                if (string.IsNullOrWhiteSpace(screen.query_delete))
                {
                    return Fail("Delete query is not configured.");
                }

                return await ExecuteMutationAsync(
                    screen.query_delete,
                    screen.query_delete_param,
                    FieldFilterParser.Parse(screen.field_filter),
                    request.Values,
                    cancellationToken);
            });

    public async Task<BaseGeneralResponse> ImportExcelAsync(
        string screenId,
        Stream stream,
        string fileName,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        var fileBytes = await ReadLimitedBytesAsync(stream, MaxImportBytes, cancellationToken);
        if (fileBytes == null)
        {
            return Fail("File size exceeds the 10MB limit.");
        }

        if (fileBytes.Length == 0)
        {
            return Fail("Excel file is required.");
        }

        var fileHash = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant();
        var requestHash = ComputeSha256($"{screenId}|{fileHash}");
        return await ExecuteIdempotentMutationAsync(
            $"/api/dynamic/screen/{screenId}/import-excel",
            idempotencyKey,
            requestHash,
            cancellationToken,
            () => ImportExcelCoreAsync(screenId, fileBytes, fileHash, fileName, cancellationToken));
    }

    private async Task<BaseGeneralResponse> ImportExcelCoreAsync(
        string screenId,
        byte[] fileBytes,
        string fileHash,
        string fileName,
        CancellationToken cancellationToken)
    {
        try
        {
            var screen = await _context.tb_screen_menu
                .FirstOrDefaultAsync(e => e.id == screenId && e.isDeleted != true, cancellationToken)
                ?? throw new InvalidOperationException("Screen menu not found.");
            if (screen.has_button_import_excel != true)
            {
                return Fail("Import Excel is not enabled for this screen.");
            }

            var import = await _context.tb_screen_menu_import_excel_process
                .FirstOrDefaultAsync(e => e.screen_menu_import_excel_process_id == screen.screen_menu_import_excel_process_id
                                          && e.isDeleted != true
                                          && e.isActive != false, cancellationToken)
                ?? throw new InvalidOperationException("Import process metadata not found.");

            if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            {
                return Fail("Only .xlsx files are supported.");
            }

            var workbookError = ValidateWorkbookContainer(fileBytes);
            if (workbookError != null)
            {
                return Fail(workbookError);
            }

            var tableName = import.table_name?.Trim() ?? string.Empty;
            if (!Regex.IsMatch(tableName, "^[A-Za-z_][A-Za-z0-9_]*$"))
            {
                return Fail("Import table name is invalid.");
            }

            using var workbookStream = new MemoryStream(fileBytes);
            XLWorkbook workbook;
            try
            {
                workbook = new XLWorkbook(workbookStream);
            }
            catch (Exception ex)
            {
                await LogErrorAsync(ex);
                return Fail("Invalid Excel file.");
            }

            using (workbook)
            {
                var sheet = workbook.Worksheets.FirstOrDefault();
                if (sheet == null)
                {
                    return Fail("Excel workbook has no worksheet.");
                }

                var range = sheet.RangeUsed();
                if (range == null)
                {
                    return Fail("Excel worksheet is empty.");
                }

                if (range.RowCount() - 1 > MaxImportRows)
                {
                    return Fail($"Import exceeds the {MaxImportRows} row limit.");
                }

                var headerRow = range.FirstRow();
                var headerCells = headerRow.CellsUsed()
                    .Where(e => !string.IsNullOrWhiteSpace(e.GetString()))
                    .GroupBy(e => e.GetString().Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(e => e.Key, e => e.First().Address.ColumnNumber, StringComparer.OrdinalIgnoreCase);

                var mappings = new List<ImportColumnMapping>();
                var fieldInput = (import.field_input ?? string.Empty)
                    .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (fieldInput.Length == 0)
                {
                    fieldInput = headerCells.Keys.ToArray();
                }

                foreach (var entry in fieldInput)
                {
                    var separator = entry.IndexOf('=');
                    var header = (separator >= 0 ? entry[..separator] : entry).Trim();
                    var column = (separator >= 0 ? entry[(separator + 1)..] : entry).Trim();
                    if (!Regex.IsMatch(column, "^[A-Za-z_][A-Za-z0-9_]*$"))
                    {
                        return Fail($"Import column '{column}' is invalid.");
                    }

                    if (!headerCells.TryGetValue(header, out var columnNumber))
                    {
                        return Fail($"Excel column '{header}' was not found.");
                    }

                    mappings.Add(new ImportColumnMapping(column, columnNumber));
                }

                if (mappings.Count == 0)
                {
                    return Fail("Import field mapping is empty.");
                }

                if (mappings.Select(e => e.Column).Distinct(StringComparer.OrdinalIgnoreCase).Count() != mappings.Count)
                {
                    return Fail("Import mapping contains duplicate columns.");
                }

                var rows = new List<List<string?>>();
                var lastRow = range.LastRow().RowNumber();
                for (var rowNumber = headerRow.RowNumber() + 1; rowNumber <= lastRow; rowNumber++)
                {
                    var row = sheet.Row(rowNumber);
                    var values = mappings
                        .Select(e => row.Cell(e.ColumnNumber).IsEmpty() ? null : row.Cell(e.ColumnNumber).GetString())
                        .ToList();
                    if (values.All(string.IsNullOrWhiteSpace))
                    {
                        continue;
                    }

                    rows.Add(values);
                    if (rows.Count > MaxImportRows)
                    {
                        return Fail($"Import exceeds the {MaxImportRows} row limit.");
                    }
                }

                if (rows.Count == 0)
                {
                    return Fail("Excel contains no data rows.");
                }

                await using var connection = new SqlConnection(_context.Database.GetConnectionString());
                await connection.OpenAsync(cancellationToken);
                var knownColumns = await ImportExecutionHelper.GetTableColumnsAsync(
                    connection,
                    null,
                    tableName,
                    _commandTimeoutSeconds,
                    cancellationToken);
                if (knownColumns.Count == 0)
                {
                    return Fail("Import target table was not found.");
                }

                var unknownColumn = mappings.FirstOrDefault(e => !knownColumns.Contains(e.Column));
                if (unknownColumn != null)
                {
                    return Fail($"Target column '{unknownColumn.Column}' was not found in {tableName}.");
                }

                var keyColumns = await ImportExecutionHelper.GetKeyColumnsAsync(
                    connection,
                    null,
                    tableName,
                    _commandTimeoutSeconds,
                    cancellationToken);
                var columns = mappings.Select(e => e.Column).ToList();
                var useUpsert = ImportExecutionHelper.ShouldUseUpsert(keyColumns, columns);
                var safeFileName = Path.GetFileName(fileName ?? string.Empty);
                if (string.IsNullOrWhiteSpace(safeFileName))
                {
                    safeFileName = "import.xlsx";
                }

                if (safeFileName.Length > 200)
                {
                    safeFileName = safeFileName[..200];
                }

                if (import.with_approval == true)
                {
                    var temporary = new tb_parameter_sytem_temporary
                    {
                        id = Guid.NewGuid(),
                        table_name = "__import__",
                        type = Const.ApprovalType.ADD,
                        created_by = _currentUser.UserId ?? "system",
                        created_date = DateTime.Now,
                        key_value = StagingKey.Truncate(safeFileName),
                        key_hash = StagingKey.ComputeHash("__import__", $"{tableName}|{fileHash}"),
                    };
                    await _context.tb_parameter_sytem_temporary.AddAsync(temporary, cancellationToken);

                    var details = new Dictionary<string, string?>
                    {
                        ["__import"] = "1",
                        ["__key"] = safeFileName,
                        ["__summary"] = $"{rows.Count} row(s) to {tableName}",
                        ["__target"] = tableName,
                        ["__columns"] = JsonSerializer.Serialize(columns),
                        ["__rows"] = JsonSerializer.Serialize(rows),
                        ["__file_name"] = safeFileName,
                        ["__file_hash"] = fileHash,
                        ["__mode"] = useUpsert ? "upsert" : "insert",
                        ["__key_columns"] = JsonSerializer.Serialize(keyColumns),
                        ["__import_id"] = import.screen_menu_import_excel_process_id,
                    };
                    foreach (var detail in details)
                    {
                        await _context.tb_parameter_sytem_temporary_detail.AddAsync(new tb_parameter_sytem_temporary_detail
                        {
                            tb_parameter_sytem_temporary_id = temporary.id,
                            column_name = detail.Key,
                            value = detail.Value,
                        }, cancellationToken);
                    }

                    try
                    {
                        await _context.SaveChangesAsync(cancellationToken);
                    }
                    catch (Exception ex) when (DbExceptionHelper.IsUniqueViolation(ex))
                    {
                        return Fail("This import is already pending approval.");
                    }

                    return Success($"{rows.Count} row(s) sent for approval.");
                }

                await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
                try
                {
                    var imported = await ImportExecutionHelper.ExecuteRowsAsync(
                        connection,
                        transaction,
                        tableName,
                        columns,
                        rows,
                        keyColumns,
                        useUpsert,
                        _commandTimeoutSeconds,
                        cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return Success($"{imported} row(s) imported from {safeFileName}.");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    throw;
                }
                catch (Exception ex) when (DbExceptionHelper.IsUniqueViolation(ex))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    await LogErrorAsync(ex);
                    return Fail("Import contains duplicate key data.");
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    await LogErrorAsync(ex);
                    return Fail("Import failed.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            return Fail("Import failed.");
        }
    }

    private sealed record ImportColumnMapping(string Column, int ColumnNumber);

    public async Task<DynamicExportResultDto> ExportTxtAsync(string screenId, DynamicLoadRequestDto request, CancellationToken cancellationToken = default)
    {
        ValidateLoadRequest(request);
        var screen = await _context.tb_screen_menu
            .FirstOrDefaultAsync(e => e.id == screenId && e.isDeleted != true, cancellationToken)
            ?? throw new InvalidOperationException("Screen menu not found.");

        var query = !string.IsNullOrWhiteSpace(screen.query_export_txt) ? screen.query_export_txt : screen.query_load;
        var queryParam = !string.IsNullOrWhiteSpace(screen.query_export_txt) ? screen.query_export_txt_param : screen.query_load_param;
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new InvalidOperationException("Screen has no export or load query.");
        }

        var fields = FieldFilterParser.Parse(screen.field_filter);
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            values[field.Id] = request.Filters.GetValueOrDefault(field.Id);
        }
        values["searchTerm"] = request.SearchTerm;
        values["sortColumn"] = request.SortColumn;
        values["sortDirection"] = request.SortDirection;
        values["sessionuserid"] = _currentUser.UserId;

        var rows = await ExecuteRowsAsync(
            query,
            queryParam,
            fields,
            values,
            maxRows: _maxExportRows,
            throwOnLimit: true,
            cancellationToken: cancellationToken);
        var columns = rows.FirstOrDefault()?.Keys.ToList() ?? new List<string>();
        var builder = new StringBuilder();
        builder.AppendLine(string.Join("|", columns.Select(ExportSanitizer.SanitizeFormula)));
        foreach (var row in rows)
        {
            builder.AppendLine(string.Join("|", columns.Select(column =>
                ExportSanitizer.SanitizeTextValue(row.GetValueOrDefault(column)))));
        }

        return new DynamicExportResultDto
        {
            FileName = $"{screenId}_{DateTime.Now:yyyyMMddHHmmss}.txt",
            Content = builder.ToString(),
        };
    }

    public Task<bool> CanAccessScreenAsync(string screenId, CancellationToken cancellationToken = default)
        => CanAccessScreenAsync(screenId, _currentUser.UserId, cancellationToken);

    private async Task<bool> CanAccessScreenAsync(string screenId, string? userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return false;
        }

        var role = await _context.um_user_group
            .FirstOrDefaultAsync(e => e.user_id == userId && e.isActive != false && e.isDeleted != true, cancellationToken);
        var groupId = role?.group_id;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return false;
        }

        if (groupId == Const.DEFAULT_GROUP_ID_ADMINISTRATOR_CODE)
        {
            return true;
        }

        return await (from groupMenu in _context.um_group_menu
                      join menu in _context.um_menu on groupMenu.menu_id equals menu.id
                      where groupMenu.group_id == groupId
                            && groupMenu.isActive != false
                            && groupMenu.isDeleted != true
                            && menu.menu_url == screenId
                            && menu.isActive != false
                            && menu.isDeleted != true
                      select menu.id).AnyAsync(cancellationToken);
    }

    public Task<DynamicLoadResultDto> LoadScreenAsync(string screenId, DynamicLoadRequestDto request, CancellationToken cancellationToken = default)
        => LoadScreenInternalAsync(screenId, request, _currentUser.UserId, cancellationToken);

    public Task<DynamicLoadResultDto> LoadScreenAsUserAsync(string screenId, DynamicLoadRequestDto request, string userId, CancellationToken cancellationToken = default)
        => LoadScreenInternalAsync(screenId, request, userId, cancellationToken);

    private async Task<DynamicLoadResultDto> LoadScreenInternalAsync(string screenId, DynamicLoadRequestDto request, string? userId, CancellationToken cancellationToken = default)
    {
        if (!await CanAccessScreenAsync(screenId, userId, cancellationToken))
        {
            throw new UnauthorizedAccessException("Screen access is denied.");
        }

        var screen = await _context.tb_screen_menu
            .FirstOrDefaultAsync(e => e.id == screenId
                                      && e.isActive != false
                                      && e.isDeleted != true
                                      && e.statusApproval == Const.StatusApproval.APPROVED, cancellationToken)
            ?? throw new InvalidOperationException("Screen menu not found.");

        if (string.IsNullOrWhiteSpace(screen.query_load))
        {
            throw new InvalidOperationException("Screen menu has no query_load.");
        }

        return await ExecuteAsync(
            screen.query_load,
            screen.query_load_param,
            FieldFilterParser.Parse(screen.field_filter),
            request,
            cancellationToken);
    }

    public async Task<List<DynamicOptionDto>> GetOptionsAsync(string screenId, string fieldId, CancellationToken cancellationToken = default)
    {
        var screen = await _context.tb_screen_menu
            .FirstOrDefaultAsync(e => e.id == screenId && e.isDeleted != true, cancellationToken)
            ?? throw new InvalidOperationException("Screen menu not found.");

        var field = FieldFilterParser.Parse(screen.field_filter)
            .FirstOrDefault(e => e.Id.Equals(fieldId, StringComparison.OrdinalIgnoreCase));
        if (field == null || !field.Type.Equals("l", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(field.Extra))
        {
            return new List<DynamicOptionDto>();
        }

        var metadataError = SqlMetadataValidator.Validate(
            field.Extra,
            SqlMetadataValidator.SqlMetadataKind.ReadOnly,
            $"field {field.Id} options");
        if (metadataError != null)
        {
            throw new InvalidOperationException("Options query is invalid.");
        }

        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(field.Extra, connection) { CommandTimeout = _commandTimeoutSeconds };
        var options = new List<DynamicOptionDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (options.Count < MaxOptions && await reader.ReadAsync(cancellationToken))
        {
            options.Add(new DynamicOptionDto
            {
                Value = reader.IsDBNull(0) ? string.Empty : Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? string.Empty,
                Text = reader.FieldCount > 1 && !reader.IsDBNull(1)
                    ? Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture) ?? string.Empty
                    : string.Empty,
            });
        }

        return options;
    }

    public async Task<DynamicReportDto?> GetReportAsync(string reportId, CancellationToken cancellationToken = default)
    {
        var report = await _context.tb_report_set
            .FirstOrDefaultAsync(e => e.id == reportId
                                      && e.isActive != false
                                      && e.isDeleted != true
                                      && e.statusApproval == Const.StatusApproval.APPROVED, cancellationToken);
        if (report == null || !await HasReportAccessAsync(reportId, _currentUser.UserId, cancellationToken))
        {
            return null;
        }

        return new DynamicReportDto
        {
            ReportId = report.id,
            Name = report.name,
            Fields = FieldFilterParser.Parse(report.filter_param),
        };
    }

    public Task<DynamicLoadResultDto> LoadReportAsync(string reportId, DynamicLoadRequestDto request, CancellationToken cancellationToken = default)
        => LoadReportInternalAsync(reportId, request, _currentUser.UserId, cancellationToken);

    public Task<DynamicLoadResultDto> LoadReportAsUserAsync(string reportId, DynamicLoadRequestDto request, string userId, CancellationToken cancellationToken = default)
        => LoadReportInternalAsync(reportId, request, userId, cancellationToken);

    private async Task<DynamicLoadResultDto> LoadReportInternalAsync(string reportId, DynamicLoadRequestDto request, string? userId, CancellationToken cancellationToken = default)
    {
        var report = await _context.tb_report_set
            .FirstOrDefaultAsync(e => e.id == reportId
                                      && e.isActive != false
                                      && e.isDeleted != true
                                      && e.statusApproval == Const.StatusApproval.APPROVED, cancellationToken)
            ?? throw new InvalidOperationException("Report not found.");

        if (!await HasReportAccessAsync(reportId, userId, cancellationToken))
        {
            throw new UnauthorizedAccessException("You do not have access to this report.");
        }

        if (string.IsNullOrWhiteSpace(report.query_list))
        {
            throw new InvalidOperationException("Report has no query_list.");
        }

        return await ExecuteAsync(
            report.query_list,
            report.query_list_param,
            FieldFilterParser.Parse(report.filter_param),
            request,
            cancellationToken);
    }

    private async Task<bool> HasReportAccessAsync(string reportId, string? userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return false;
        }

        var role = await _context.um_user_group
            .FirstOrDefaultAsync(e => e.user_id == userId && e.isActive != false && e.isDeleted != true, cancellationToken);
        var group = role?.group_id;
        if (string.IsNullOrWhiteSpace(group))
        {
            return false;
        }

        if (string.Equals(group, Const.DEFAULT_GROUP_ID_ADMINISTRATOR_CODE, StringComparison.Ordinal))
        {
            return true;
        }

        return await _context.rf_group_access_report_set.AnyAsync(e =>
            e.group_id == group
            && e.report_set_id == reportId
            && e.isActive != false
            && e.isDeleted != true
            && e.statusApproval == Const.StatusApproval.APPROVED, cancellationToken);
    }

    private async Task<DynamicLoadResultDto> ExecuteAsync(
        string query,
        string? queryParam,
        List<DynamicFieldDto> fields,
        DynamicLoadRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ValidateLoadRequest(request);
        var page = Math.Clamp(request.PageNumber <= 0 ? 1 : request.PageNumber, 1, MaxPageNumber);
        var pageSize = request.PageSize <= 0 ? 10 : Math.Min(request.PageSize, 200);
        var tokens = FieldFilterParser.ParseParams(queryParam);
        var hasPlaceholders = Regex.IsMatch(query, @"\{(\d+)\}");
        var isExec = Regex.IsMatch(query, @"^\s*(EXEC|EXECUTE)\b", RegexOptions.IgnoreCase);

        if (tokens.Any(e => e.IsNamed) && tokens.Any(e => !e.IsNamed))
        {
            throw new InvalidOperationException("Parameter mapping must be consistently positional or named.");
        }

        var values = new Dictionary<int, string?>();
        for (var index = 0; index < tokens.Count; index++)
        {
            values[index] = ResolveToken(tokens[index].Tag, fields, request);        }

        var likeModes = new Dictionary<int, string>();
        var preparedQuery = PreparePlaceholders(query, tokens, values, likeModes);
        if (hasPlaceholders && tokens.Count == 0)
        {
            throw new InvalidOperationException("query_load_param is required when the query contains placeholders.");
        }

        if (isExec)
        {
            return await ExecuteExecAsync(preparedQuery, tokens, values, likeModes, fields, page, pageSize, request, hasPlaceholders, cancellationToken);
        }

        if (Regex.IsMatch(preparedQuery, @"\bORDER\s+BY\b", RegexOptions.IgnoreCase))
        {
            throw new InvalidOperationException("SELECT query must not contain ORDER BY; the engine applies paging and sorting.");
        }

        return await ExecuteSelectAsync(preparedQuery, tokens, values, likeModes, fields, page, pageSize, request, cancellationToken);
    }

    private async Task<DynamicLoadResultDto> ExecuteSelectAsync(
        string query,
        List<DynamicParamToken> tokens,
        Dictionary<int, string?> values,
        Dictionary<int, string> likeModes,
        List<DynamicFieldDto> fields,
        int page,
        int pageSize,
        DynamicLoadRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var sortColumn = fields.FirstOrDefault(e => e.Id.Equals(request.SortColumn, StringComparison.OrdinalIgnoreCase))?.Id
                         ?? fields.FirstOrDefault()?.Id
                         ?? "1";
        if (!Regex.IsMatch(sortColumn, @"^[A-Za-z_][A-Za-z0-9_]*$"))
        {
            sortColumn = "1";
        }

        var direction = string.Equals(request.SortDirection, "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        var offset = (page - 1) * pageSize;

        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);

        await using var schemaCommand = new SqlCommand($"SELECT TOP 0 * FROM ({query}) q", connection)
        {
            CommandTimeout = _commandTimeoutSeconds,
        };
        AddParameters(schemaCommand, tokens, values, likeModes, skipTotal: true);
        var resultColumns = new List<string>();
        await using (var schemaReader = await schemaCommand.ExecuteReaderAsync(cancellationToken))
        {
            for (var index = 0; index < schemaReader.FieldCount; index++)
            {
                resultColumns.Add(schemaReader.GetName(index));
            }
        }

        var sourceQuery = query;
        var searchTerm = request.SearchTerm?.Trim();
        var isSearching = !string.IsNullOrWhiteSpace(searchTerm) && resultColumns.Count > 0;
        if (isSearching)
        {
            var searchColumns = string.Join(" OR ", resultColumns.Select(column =>
                $"CAST(src.[{column.Replace("]", "]]", StringComparison.Ordinal)}] AS nvarchar(max)) LIKE @search ESCAPE '\\'"));
            sourceQuery = $"SELECT * FROM ({query}) src WHERE {searchColumns}";
        }

        var countQuery = $"SELECT COUNT(*) FROM ({sourceQuery}) q";
        var resolvedSort = resultColumns.FirstOrDefault(e => e.Equals(request.SortColumn, StringComparison.OrdinalIgnoreCase))
                           ?? resultColumns.FirstOrDefault()
                           ?? sortColumn;
        var orderBy = resolvedSort == "1" ? "(SELECT NULL)" : $"[{resolvedSort}]";
        var dataQuery = $"SELECT * FROM ({sourceQuery}) q ORDER BY {orderBy} {direction} OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY";

        await using var countCommand = new SqlCommand(countQuery, connection)
        {
            CommandTimeout = _commandTimeoutSeconds,
        };
        AddParameters(countCommand, tokens, values, likeModes, skipTotal: true);
        if (isSearching)
        {
            countCommand.Parameters.AddWithValue("@search", $"%{EscapeLike(searchTerm!)}%");
        }
        var total = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

        await using var dataCommand = new SqlCommand(dataQuery, connection)
        {
            CommandTimeout = _commandTimeoutSeconds,
        };
        dataCommand.Parameters.AddWithValue("@offset", offset);
        dataCommand.Parameters.AddWithValue("@pageSize", pageSize);
        AddParameters(dataCommand, tokens, values, likeModes, skipTotal: true);
        if (isSearching)
        {
            dataCommand.Parameters.AddWithValue("@search", $"%{EscapeLike(searchTerm!)}%");
        }

        var (columns, rows) = await ReadRowsAsync(dataCommand, cancellationToken);
        return new DynamicLoadResultDto
        {
            Fields = fields,
            Columns = columns,
            Rows = rows,
            TotalCount = total,
        };
    }

    private async Task<DynamicLoadResultDto> ExecuteExecAsync(
        string query,
        List<DynamicParamToken> tokens,
        Dictionary<int, string?> values,
        Dictionary<int, string> likeModes,
        List<DynamicFieldDto> fields,
        int page,
        int pageSize,
        DynamicLoadRequestDto request,
        bool hasPlaceholders,
        CancellationToken cancellationToken = default)
    {
        var commandText = query.Trim().TrimEnd(';');
        var totalParameterName = "@totalOutput";
        var outputIndex = tokens.FindIndex(e => e.Tag.Equals("totalCount", StringComparison.OrdinalIgnoreCase));
        var named = tokens.Any(e => e.IsNamed);

        if (!hasPlaceholders && tokens.Count > 0)
        {
            var arguments = new List<string>();
            for (var index = 0; index < tokens.Count; index++)
            {
                if (index == outputIndex)
                {
                    continue;
                }

                if (named)
                {
                    if (string.IsNullOrWhiteSpace(tokens[index].Name) || !Regex.IsMatch(tokens[index].Name!, @"^@[A-Za-z_][A-Za-z0-9_]*$"))
                    {
                        throw new InvalidOperationException("Invalid named parameter.");
                    }

                    arguments.Add($"{tokens[index].Name} = @p{index}");
                }
                else
                {
                    arguments.Add($"@p{index}");
                }
            }

            if (outputIndex >= 0)
            {
                if (named)
                {
                    if (string.IsNullOrWhiteSpace(tokens[outputIndex].Name) || !Regex.IsMatch(tokens[outputIndex].Name!, @"^@[A-Za-z_][A-Za-z0-9_]*$"))
                    {
                        throw new InvalidOperationException("Invalid totalCount parameter name.");
                    }

                    arguments.Add($"{tokens[outputIndex].Name} = {totalParameterName} OUTPUT");
                }
                else
                {
                    arguments.Add($"{totalParameterName} OUTPUT");
                }
            }

            if (arguments.Count > 0)
            {
                commandText += " " + string.Join(", ", arguments);
            }
        }
        else if (outputIndex >= 0)
        {
            commandText += $" {totalParameterName} OUTPUT";
        }

        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(commandText, connection) { CommandTimeout = _commandTimeoutSeconds };
        command.Parameters.AddWithValue("@page", page);
        command.Parameters.AddWithValue("@pageSize", pageSize);
        AddParameters(command, tokens, values, likeModes, skipTotal: true);
        var total = command.Parameters.Add(totalParameterName, SqlDbType.Int);
        total.Direction = ParameterDirection.Output;

        var (columns, rows) = await ReadRowsAsync(command, cancellationToken);
        var totalCount = total.Value == DBNull.Value ? 0 : Convert.ToInt32(total.Value, CultureInfo.InvariantCulture);
        return new DynamicLoadResultDto
        {
            Fields = fields,
            Columns = columns,
            Rows = rows,
            TotalCount = totalCount,
        };
    }

    private static async Task<(List<string> Columns, List<Dictionary<string, object>> Rows)> ReadRowsAsync(SqlCommand command, CancellationToken cancellationToken = default)
    {
        var columns = new List<string>();
        var rows = new List<Dictionary<string, object>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        for (var index = 0; index < reader.FieldCount; index++)
        {
            columns.Add(reader.GetName(index));
        }

        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                row[reader.GetName(index)] = reader.IsDBNull(index)
                    ? string.Empty
                    : NormalizeValue(reader.GetValue(index)) ?? string.Empty;
            }

            rows.Add(row);
        }

        return (columns, rows);
    }

    private static object? NormalizeValue(object value) => value switch
    {
        DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        bool boolean => boolean,
        byte[] bytes => Convert.ToBase64String(bytes),
        _ => value,
    };

    private string? ResolveToken(string tag, List<DynamicFieldDto> fields, DynamicLoadRequestDto request)
    {
        return tag.ToLowerInvariant() switch
        {
            "page" => request.PageNumber.ToString(CultureInfo.InvariantCulture),
            "pagesize" => request.PageSize.ToString(CultureInfo.InvariantCulture),
            "searchterm" => request.SearchTerm,
            "sortcolumn" => request.SortColumn,
            "sortdirection" => string.Equals(request.SortDirection, "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC",
            "sessionuserid" => _currentUser.UserId,
            "entity" => null,
            "totalcount" => null,
            _ => ResolveFieldValue(tag, fields, request),
        };
    }

    private string? ResolveFieldValue(string tag, List<DynamicFieldDto> fields, DynamicLoadRequestDto request)
    {
        var field = fields.FirstOrDefault(e => e.Id.Equals(tag, StringComparison.OrdinalIgnoreCase));
        if (field != null && field.Type.Equals("h", StringComparison.OrdinalIgnoreCase)
            && field.Extra?.Equals("sessionuserid", StringComparison.OrdinalIgnoreCase) == true)
        {
            return _currentUser.UserId;
        }

        if (field != null && field.Type.Equals("h", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(field.Extra))
        {
            return field.Extra;
        }

        return request.Filters.GetValueOrDefault(tag);
    }

    private static string PreparePlaceholders(
        string query,
        List<DynamicParamToken> tokens,
        Dictionary<int, string?> values,
        Dictionary<int, string> likeModes)
    {
        var result = query;
        result = Regex.Replace(result, @"'%\s*\{(\d+)\}\s*%'", match =>
        {
            likeModes[int.Parse(match.Groups[1].Value)] = "both";
            return "@p" + match.Groups[1].Value;
        });
        result = Regex.Replace(result, @"'\{(\d+)\}\s*%'", match =>
        {
            likeModes[int.Parse(match.Groups[1].Value)] = "end";
            return "@p" + match.Groups[1].Value;
        });
        result = Regex.Replace(result, @"'%\s*\{(\d+)\}'", match =>
        {
            likeModes[int.Parse(match.Groups[1].Value)] = "start";
            return "@p" + match.Groups[1].Value;
        });
        result = Regex.Replace(result, @"'\{(\d+)\}'", match => "@p" + match.Groups[1].Value);
        result = Regex.Replace(result, @"\{(\d+)\}", match => "@p" + match.Groups[1].Value);
        return result;
    }

    private async Task<BaseGeneralResponse> ExecuteMutationAsync(
        string query,
        string? queryParam,
        List<DynamicFieldDto> fields,
        Dictionary<string, string?> values,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var tokens = FieldFilterParser.ParseParams(queryParam);
            var indexed = new Dictionary<int, string?>();
            for (var index = 0; index < tokens.Count; index++)
            {
                indexed[index] = ResolveMutationValue(tokens[index].Tag, fields, values);
            }

            var likeModes = new Dictionary<int, string>();
            var hasPlaceholders = Regex.IsMatch(query, @"\{(\d+)\}");
            var commandText = PreparePlaceholders(query.Trim(), tokens, indexed, likeModes);
            if (!hasPlaceholders && Regex.IsMatch(commandText, @"^\s*(EXEC|EXECUTE)\b", RegexOptions.IgnoreCase) && tokens.Count > 0)
            {
                commandText += " " + BuildExecArguments(tokens);
            }

            await using var connection = new SqlConnection(_context.Database.GetConnectionString());
            await connection.OpenAsync(cancellationToken);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
            try
            {
                await using var command = new SqlCommand(commandText, connection, transaction)
                {
                    CommandTimeout = _commandTimeoutSeconds,
                };
                AddParameters(command, tokens, indexed, likeModes, skipTotal: true);
                var affectedRows = await command.ExecuteNonQueryAsync(cancellationToken);
                if (affectedRows == 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return Fail("No rows were affected.");
                }

                await transaction.CommitAsync(cancellationToken);
                return Success("Action completed.");
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            return Fail("Action failed.");
        }
    }

    private async Task<List<Dictionary<string, object?>>> ExecuteRowsAsync(
        string query,
        string? queryParam,
        List<DynamicFieldDto> fields,
        Dictionary<string, string?> values,
        int? maxRows = null,
        bool throwOnLimit = false,
        CancellationToken cancellationToken = default)
    {
        var tokens = FieldFilterParser.ParseParams(queryParam);
        var indexed = new Dictionary<int, string?>();
        for (var index = 0; index < tokens.Count; index++)
        {
            indexed[index] = ResolveMutationValue(tokens[index].Tag, fields, values);
        }

        var likeModes = new Dictionary<int, string>();
        var hasPlaceholders = Regex.IsMatch(query, @"\{(\d+)\}");
        var commandText = PreparePlaceholders(query.Trim().TrimEnd(';'), tokens, indexed, likeModes);
        if (!hasPlaceholders && Regex.IsMatch(commandText, @"^\s*(EXEC|EXECUTE)\b", RegexOptions.IgnoreCase) && tokens.Count > 0)
        {
            commandText += " " + BuildExecArguments(tokens);
        }

        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(commandText, connection) { CommandTimeout = _commandTimeoutSeconds };
        AddParameters(command, tokens, indexed, likeModes, skipTotal: true);

        var rows = new List<Dictionary<string, object?>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (maxRows.HasValue && rows.Count >= maxRows.Value)
            {
                if (throwOnLimit)
                {
                    throw new InvalidOperationException($"Export exceeds the maximum of {maxRows.Value} rows.");
                }

                break;
            }

            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                row[reader.GetName(index)] = reader.IsDBNull(index) ? null : NormalizeValue(reader.GetValue(index));
            }

            rows.Add(row);
        }

        return rows;
    }

    private string? ResolveMutationValue(string tag, List<DynamicFieldDto> fields, Dictionary<string, string?> values)
    {
        if (tag.Equals("sessionuserid", StringComparison.OrdinalIgnoreCase))
        {
            return _currentUser.UserId;
        }

        var field = fields.FirstOrDefault(e =>
            e.Id.Equals(tag, StringComparison.OrdinalIgnoreCase)
            || NormalizeKey(e.Id) == NormalizeKey(tag));
        var value = values.GetValueOrDefault(tag)
                    ?? (field != null ? values.GetValueOrDefault(field.Id) : null)
                    ?? values.FirstOrDefault(e => NormalizeKey(e.Key) == NormalizeKey(tag)).Value;

        if (field != null && (field.Type == "cb" || field.Type == "bit"))
        {
            return value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ? "1" : "0";
        }

        return value;
    }

    private static string BuildExecArguments(List<DynamicParamToken> tokens)
    {
        var named = tokens.Any(e => e.IsNamed);
        var arguments = new List<string>();
        for (var index = 0; index < tokens.Count; index++)
        {
            if (tokens[index].Tag.Equals("totalCount", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (named)
            {
                if (string.IsNullOrWhiteSpace(tokens[index].Name)
                    || !Regex.IsMatch(tokens[index].Name!, @"^@[A-Za-z_][A-Za-z0-9_]*$"))
                {
                    throw new InvalidOperationException("Invalid named parameter.");
                }

                arguments.Add($"{tokens[index].Name} = @p{index}");
            }
            else
            {
                arguments.Add($"@p{index}");
            }
        }

        return string.Join(", ", arguments);
    }

    private static string NormalizeKey(string key) => key.Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    private static void AddParameters(
        SqlCommand command,
        List<DynamicParamToken> tokens,
        Dictionary<int, string?> values,
        Dictionary<int, string> likeModes,
        bool skipTotal)
    {
        for (var index = 0; index < tokens.Count; index++)
        {
            if (skipTotal && tokens[index].Tag.Equals("totalCount", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = values.GetValueOrDefault(index);
            if (likeModes.TryGetValue(index, out var mode) && value != null)
            {
                value = mode switch
                {
                    "both" => $"%{value}%",
                    "start" => $"%{value}",
                    "end" => $"{value}%",
                    _ => value,
                };
            }

            command.Parameters.AddWithValue($"@p{index}", string.IsNullOrEmpty(value) ? DBNull.Value : value);
        }
    }

    private static BaseGeneralResponse Success(string message) => new()
    {
        Success = true,
        Code = Const.SUCCESS_CODE,
        Message = message,
    };

    private static BaseGeneralResponse Fail(string message) => new()
    {
        Success = false,
        Code = Const.ERROR_CODE,
        Message = message,
    };
}
