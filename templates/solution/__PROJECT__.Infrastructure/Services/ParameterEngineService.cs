using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.DTOs.Parameter;
using __PROJECT__.Application.Exceptions;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;
using __PROJECT__.Infrastructure.Data;
using __PROJECT__.Infrastructure.Dynamic;

namespace __PROJECT__.Infrastructure.Services;

public class ParameterEngineService : IParameterEngineService
{
    private const string EmailProviderTable = "rf_email_provider";

    private static readonly HashSet<string> AllowedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "rf_default_value",
        "rf_email_provider",
        "rf_email_template",
        "rf_files_upload_type",
        "rf_group_access_report_set",
        "rf_message",
        "rf_notification_type",
        "tb_parameter_system",
        "tb_parameter_system_detail",
        "tb_report_set",
        "tb_screen_menu",
        "__import__",
    };

    private static readonly string[] AllowedTableNames = AllowedTables.ToArray();

    private readonly __PROJECT__DbContext _context;
    private readonly AuditLogDbContext _audit;
    private readonly ICurrentUserService _currentUser;
    private readonly IErrorLogService _errorLog;
    private readonly IConfiguration _configuration;
    private readonly IPermissionService _permissions;

    public ParameterEngineService(
        __PROJECT__DbContext context,
        AuditLogDbContext audit,
        ICurrentUserService currentUser,
        IErrorLogService errorLog,
        IConfiguration configuration,
        IPermissionService permissions)
    {
        _context = context;
        _audit = audit;
        _currentUser = currentUser;
        _errorLog = errorLog;
        _configuration = configuration;
        _permissions = permissions;
    }

    private string Actor => _currentUser.UserId ?? "system";

    private Task LogErrorAsync(Exception exception)
        => _errorLog.LogAsync("ParameterEngine", "ERROR", exception);

    private async Task<BaseGeneralResponse?> ValidateFourEyesAsync(tb_parameter_sytem_temporary temporary, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(temporary.created_by)
            || !string.Equals(Actor, temporary.created_by, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (await _permissions.IsSuperAdminAsync(_currentUser.UserId, cancellationToken))
        {
            return null;
        }

        return Fail("Approver must be different from the requester.");
    }

    private static string? ValidateMetadataValues(
        string tableName,
        IEnumerable<KeyValuePair<string, string?>> values)
    {
        foreach (var pair in values)
        {
            var column = pair.Key.Contains('.')
                ? pair.Key[(pair.Key.LastIndexOf('.') + 1)..]
                : pair.Key;
            var normalized = column.ToLowerInvariant();
            string? error = normalized switch
            {
                "query_load" or "query_export_txt" or "modal_detail_field_query" or "query_list" or "field_reff"
                    => SqlMetadataValidator.Validate(pair.Value, SqlMetadataValidator.SqlMetadataKind.ReadOnly, column),
                "query_process" or "query_delete" or "modal_save_process_query"
                    => SqlMetadataValidator.Validate(pair.Value, SqlMetadataValidator.SqlMetadataKind.Mutation, column),
                "field_filter" or "filter_param"
                    => ValidateFieldFilterMetadata(pair.Value, column),
                "table_name" when pair.Key.StartsWith("import.", StringComparison.OrdinalIgnoreCase)
                                  || string.Equals(tableName, "tb_screen_menu_import_excel_process", StringComparison.OrdinalIgnoreCase)
                                  || string.Equals(tableName, "__import__", StringComparison.OrdinalIgnoreCase)
                    => ValidateImportTable(pair.Value),
                _ => null,
            };
            if (error != null)
            {
                return error;
            }
        }

        return null;
    }

    private static string? ValidateFieldFilterMetadata(string? fieldFilter, string fieldName)
    {
        foreach (var field in FieldFilterParser.Parse(fieldFilter))
        {
            if (!string.Equals(field.Type, "l", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(field.Extra))
            {
                continue;
            }

            var error = SqlMetadataValidator.Validate(
                field.Extra,
                SqlMetadataValidator.SqlMetadataKind.ReadOnly,
                $"{fieldName}.{field.Id}");
            if (error != null)
            {
                return error;
            }
        }

        return null;
    }

    private static string? ValidateImportTable(string? tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            return null;
        }

        var trimmed = tableName.Trim();
        var identifierError = SqlMetadataValidator.ValidateIdentifier(trimmed, "table_name");
        if (identifierError != null)
        {
            return identifierError;
        }

        if (!AllowedTables.Contains(trimmed) || string.Equals(trimmed, "__import__", StringComparison.OrdinalIgnoreCase))
        {
            return "table_name is not a registered parameter table.";
        }

        return null;
    }

    public async Task<List<ParameterCardDto>> GetCardsAsync(CancellationToken cancellationToken = default)
    {
        var pending = await _context.tb_parameter_sytem_temporary
            .Where(e => e.table_name != null)
            .GroupBy(e => e.table_name!)
            .Select(e => new { TableName = e.Key, Count = e.Count() })
            .ToDictionaryAsync(e => e.TableName, e => e.Count, cancellationToken);

        var cards = await _context.tb_parameter_system
            .OrderBy(e => e.description)
            .Select(e => new ParameterCardDto
            {
                Id = e.table_name,
                Description = e.description,
                IsParamMaker = e.is_param_maker == true,
                IsParamApproval = e.is_param_approval == true,
                IsParamUpload = e.is_param_upload == true,
                Icon = e.icon,
            })
            .ToListAsync(cancellationToken);

        foreach (var card in cards)
        {
            var tableName = card.Id;
            card.Id = ParameterReference.Encode(tableName);
            card.HasWaitingApproval = pending.GetValueOrDefault(tableName) > 0;
        }

        return cards;
    }

    public async Task<List<ParameterFieldDto>> GetFieldsAsync(string tableName, CancellationToken cancellationToken = default)
    {
        tableName = NormalizeTable(tableName);
        var fields = await _context.tb_parameter_system_detail
            .Where(e => e.table_name == tableName)
            .OrderBy(e => e.order_seq)
            .Select(e => new ParameterFieldDto
            {
                FieldId = e.field_name,
                FieldDesc = e.field_desc,
                FieldType = e.field_type,
                FieldReff = e.field_reff,
                IsMandatory = e.is_mandatory == true,
                FieldKey = e.field_key == true,
                IsGroupBy = e.is_group_by == true,
                IsOrderable = e.is_orderable == true,
                OrderSeq = e.order_seq,
                AddClass = e.add_class,
            })
            .ToListAsync(cancellationToken);

        if (fields.Count == 0)
        {
            return await IntrospectFieldsAsync(tableName, cancellationToken);
        }

        return ApplyFieldIds(fields, tableName);
    }

    public async Task<Dictionary<string, List<DropdownItemDto>>> GetOptionsAsync(string tableName, CancellationToken cancellationToken = default)
    {
        tableName = NormalizeTable(tableName);
        var fields = await GetFieldsAsync(tableName, cancellationToken);
        var result = new Dictionary<string, List<DropdownItemDto>>(StringComparer.OrdinalIgnoreCase);

        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);

        foreach (var field in fields.Where(e => string.Equals(e.FieldType, "list", StringComparison.OrdinalIgnoreCase)))
        {
            if (string.IsNullOrWhiteSpace(field.FieldReff)
                || !field.FieldReff.TrimStart().StartsWith("select", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                using var command = new SqlCommand(field.FieldReff, connection);
                using var reader = await command.ExecuteReaderAsync(cancellationToken);
                var options = new List<DropdownItemDto>();
                while (await reader.ReadAsync(cancellationToken))
                {
                    options.Add(new DropdownItemDto
                    {
                        Value = reader.GetValue(0)?.ToString() ?? string.Empty,
                        Text = reader.GetValue(1)?.ToString() ?? string.Empty,
                    });
                }
                result[field.FieldName] = options;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                await LogErrorAsync(ex);
                result[field.FieldName] = new List<DropdownItemDto>();
            }
        }

        return result;
    }

    public async Task<GeneralListResponseDto<ParameterApprovalRowDto>> GetApprovalRowsAsync(string tableName, DataTableRequestDto request, CancellationToken cancellationToken = default)
    {
        tableName = NormalizeTable(tableName);
        var page = Math.Max(1, request.PageNumber);
        var pageSize = request.PageSize <= 0 ? 10 : Math.Min(request.PageSize, 200);
        var search = string.IsNullOrWhiteSpace(request.SearchTerm) ? null : request.SearchTerm.Trim();
        if (search is { Length: > 200 })
        {
            search = search[..200];
        }

        var descending = string.Equals(request.SortDirection, "desc", StringComparison.OrdinalIgnoreCase);
        var sortRaw = (request.SortColumn ?? string.Empty).Trim();
        var typeExpression = "CASE t.type WHEN N'A' THEN N'Insert' WHEN N'M' THEN N'Modify' WHEN N'D' THEN N'Delete' ELSE t.type END";
        var orderBy = sortRaw.ToLowerInvariant() switch
        {
            "typeparameter" => $"{typeExpression} {(descending ? "DESC" : "ASC")}, t.id",
            "" or "idpending" => $"t.id {(descending ? "DESC" : "ASC")}",
            _ when Regex.IsMatch(sortRaw, "^[A-Za-z_][A-Za-z0-9_]*$") =>
                $"(SELECT TOP (1) d.value FROM dbo.tb_parameter_sytem_temporary_detail d " +
                $"WHERE d.tb_parameter_sytem_temporary_id = t.id AND d.column_name = @sortColumn) " +
                $"{(descending ? "DESC" : "ASC")}, t.id",
            _ => "t.id",
        };

        var where = "t.table_name = @tableName AND t.type IN (N'A', N'M', N'D')";
        if (search != null)
        {
            where += " AND (CONVERT(nvarchar(36), t.id) LIKE @search ESCAPE '\\'" +
                     $" OR {typeExpression} LIKE @search ESCAPE '\\'" +
                     " OR EXISTS (SELECT 1 FROM dbo.tb_parameter_sytem_temporary_detail d" +
                     " WHERE d.tb_parameter_sytem_temporary_id = t.id" +
                     " AND d.column_name <> N'__key'" +
                     " AND d.column_name <> N'__expected_row_version'" +
                     " AND d.column_name NOT IN (N'approval_type_id', N'approved_by', N'approved_date', N'created_by', N'created_date', N'modified_by', N'modified_date', N'deleted_by', N'deleted_date', N'status_approval')" +
                     " AND d.column_name <> N'configuration_json'" +
                     " AND LOWER(d.column_name) NOT LIKE N'%password%'" +
                     " AND LOWER(d.column_name) NOT LIKE N'%secret%'" +
                     " AND LOWER(d.column_name) NOT LIKE N'%refresh_token%'" +
                     " AND d.value LIKE @search ESCAPE '\\'))";
        }

        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);

        int total;
        await using (var countCommand = new SqlCommand(
                         $"SELECT COUNT(*) FROM dbo.tb_parameter_sytem_temporary t WHERE {where}",
                         connection))
        {
            countCommand.Parameters.AddWithValue("@tableName", tableName);
            if (search != null)
            {
                countCommand.Parameters.AddWithValue("@search", $"%{EscapeLike(search)}%");
            }

            total = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }

        var pageRows = new List<(Guid Id, string? Type)>();
        if (total > 0)
        {
            await using var command = new SqlCommand(
                $"SELECT t.id, t.type FROM dbo.tb_parameter_sytem_temporary t WHERE {where} " +
                $"ORDER BY {orderBy} OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY",
                connection);
            command.Parameters.AddWithValue("@tableName", tableName);
            if (search != null)
            {
                command.Parameters.AddWithValue("@search", $"%{EscapeLike(search)}%");
            }

            if (orderBy.Contains("@sortColumn", StringComparison.Ordinal))
            {
                command.Parameters.AddWithValue("@sortColumn", sortRaw);
            }

            command.Parameters.AddWithValue("@offset", (page - 1) * pageSize);
            command.Parameters.AddWithValue("@pageSize", pageSize);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                pageRows.Add((reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
            }
        }

        var details = await LoadDetailsAsync(pageRows.Select(e => e.Id), cancellationToken);
        var data = pageRows.Select(row =>
        {
            var fields = details.GetValueOrDefault(row.Id) ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in fields.Keys.Where(IsSensitiveParameterColumn).ToList())
            {
                fields.Remove(key);
            }

            fields.Remove("__expected_row_version");
            return new ParameterApprovalRowDto
            {
                IdPending = row.Id,
                TypeParameter = row.Type == Const.ApprovalType.ADD ? "Insert" : TypeLabel(row.Type),
                Fields = fields,
            };
        }).ToList();

        return new GeneralListResponseDto<ParameterApprovalRowDto>
        {
            Data = data,
            TotalCount = total,
        };
    }

    public async Task<ParameterListResponseDto> GetListAsync(string tableName, DataTableRequestDto request, CancellationToken cancellationToken = default)
    {
        tableName = NormalizeTable(tableName);
        if (string.Equals(tableName, EmailProviderTable, StringComparison.OrdinalIgnoreCase))
        {
            return await GetEmailProviderListAsync(tableName, request, cancellationToken);
        }

        var fields = await GetFieldsAsync(tableName, cancellationToken);
        var keyFields = GetKeyFields(fields);
        var searchFields = fields.Where(e => !string.Equals(e.FieldType, "bit", StringComparison.OrdinalIgnoreCase)).Take(8).ToList();

        var page = Math.Max(1, request.PageNumber);
        var pageSize = request.PageSize <= 0 ? 10 : Math.Min(request.PageSize, 200);
        var search = string.IsNullOrWhiteSpace(request.SearchTerm) ? null : request.SearchTerm.Trim();
        var sortField = fields.FirstOrDefault(e => string.Equals(e.FieldName, request.SortColumn, StringComparison.OrdinalIgnoreCase))?.FieldName
                        ?? keyFields.First().FieldName;
        var descending = string.Equals(request.SortDirection, "desc", StringComparison.OrdinalIgnoreCase);

        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        var hasRowVersion = await HasColumnAsync(connection, tableName, "row_version", cancellationToken);

        var filters = new List<string>();
        if (search != null)
        {
            filters.Add("(" + string.Join(" OR ", searchFields.Select(e => $"CAST({Quote(e.FieldName)} AS nvarchar(1000)) LIKE @search")) + ")");
        }

        if (await HasColumnAsync(connection, tableName, "is_deleted", cancellationToken))
        {
            filters.Add("[is_deleted] = 0");
        }

        var where = filters.Count > 0 ? " WHERE " + string.Join(" AND ", filters) : string.Empty;

        var countCommand = new SqlCommand($"SELECT COUNT(*) FROM [dbo].{Quote(tableName)}{where}", connection);
        if (search != null)
        {
            countCommand.Parameters.AddWithValue("@search", $"%{search}%");
        }
        var total = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

        var command = new SqlCommand(
            $"SELECT * FROM [dbo].{Quote(tableName)}{where} ORDER BY {Quote(sortField)} {(descending ? "DESC" : "ASC")} " +
            "OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY", connection);
        command.Parameters.AddWithValue("@offset", (page - 1) * pageSize);
        command.Parameters.AddWithValue("@pageSize", pageSize);
        if (search != null)
        {
            command.Parameters.AddWithValue("@search", $"%{search}%");
        }

        var rows = new List<Dictionary<string, string>>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var field in fields)
                {
                    var ordinal = reader.GetOrdinal(field.FieldName);
                    row[field.FieldName] = reader.IsDBNull(ordinal) ? string.Empty : FormatValue(reader.GetValue(ordinal), field.FieldType) ?? string.Empty;
                }

                row["__key"] = EncodeKey(keyFields.Select(e => row.GetValueOrDefault(e.FieldName)).ToList());
                if (hasRowVersion)
                {
                    var rowVersionOrdinal = reader.GetOrdinal("row_version");
                    if (!reader.IsDBNull(rowVersionOrdinal))
                    {
                        row["__row_version"] = Convert.ToBase64String((byte[])reader.GetValue(rowVersionOrdinal));
                    }
                }

                rows.Add(row);
            }
        }

        return new ParameterListResponseDto
        {
            Fields = fields,
            Rows = rows,
            KeyField = string.Join("+", keyFields.Select(e => e.FieldName)),
            Pagination = new PaginationInfo
            {
                PageNumber = page,
                PageSize = pageSize,
                TotalCount = total,
            },
        };
    }

    public async Task<Dictionary<string, string>?> GetAsync(string tableName, string? key, CancellationToken cancellationToken = default)
    {
        tableName = NormalizeTable(tableName);
        if (string.Equals(tableName, EmailProviderTable, StringComparison.OrdinalIgnoreCase))
        {
            return await GetEmailProviderAsync(key, cancellationToken);
        }

        var fields = await GetFieldsAsync(tableName, cancellationToken);
        var keyFields = GetKeyFields(fields);
        var keyValues = DecodeKey(key);
        if (keyValues.Count != keyFields.Count)
        {
            return null;
        }

        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);

        var where = string.Join(" AND ", keyFields.Select((field, index) => $"{Quote(field.FieldName)} = @k{index}"));
        if (await HasColumnAsync(connection, tableName, "is_deleted", cancellationToken))
        {
            where += " AND [is_deleted] = 0";
        }

        var command = new SqlCommand($"SELECT TOP 1 * FROM [dbo].{Quote(tableName)} WHERE {where}", connection);
        for (var index = 0; index < keyFields.Count; index++)
        {
            command.Parameters.AddWithValue($"@k{index}", ParseParameter(keyValues[index], keyFields[index].FieldType));
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            var ordinal = reader.GetOrdinal(field.FieldName);
            row[field.FieldName] = reader.IsDBNull(ordinal) ? string.Empty : FormatValue(reader.GetValue(ordinal), field.FieldType) ?? string.Empty;
        }

        row["__key"] = EncodeKey(keyFields.Select(e => row.GetValueOrDefault(e.FieldName)).ToList());
        try
        {
            var rowVersionOrdinal = reader.GetOrdinal("row_version");
            if (!reader.IsDBNull(rowVersionOrdinal))
            {
                row["__row_version"] = Convert.ToBase64String((byte[])reader.GetValue(rowVersionOrdinal));
            }
        }
        catch (IndexOutOfRangeException)
        {
            // Table has no row_version column.
        }

        return row;
    }

    private async Task<ParameterListResponseDto> GetEmailProviderListAsync(
        string tableName,
        DataTableRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var fields = await GetFieldsAsync(tableName, cancellationToken);
        var page = Math.Max(1, request.PageNumber);
        var pageSize = request.PageSize <= 0 ? 10 : Math.Min(request.PageSize, 200);
        var search = string.IsNullOrWhiteSpace(request.SearchTerm) ? null : request.SearchTerm.Trim();

        var query = _context.rf_email_provider
            .Where(e => e.isDeleted != true);

        if (search != null)
        {
            query = query.Where(e =>
                (e.provider_name != null && e.provider_name.Contains(search))
                || e.provider_type.Contains(search)
                || (e.from_email != null && e.from_email.Contains(search)));
        }

        var descending = string.Equals(request.SortDirection, "desc", StringComparison.OrdinalIgnoreCase);
        query = (request.SortColumn ?? string.Empty).ToLowerInvariant() switch
        {
            "provider_type" => descending ? query.OrderByDescending(e => e.provider_type) : query.OrderBy(e => e.provider_type),
            "provider_name" => descending ? query.OrderByDescending(e => e.provider_name) : query.OrderBy(e => e.provider_name),
            "from_email" => descending ? query.OrderByDescending(e => e.from_email) : query.OrderBy(e => e.from_email),
            "priority" => descending ? query.OrderByDescending(e => e.priority ?? 100) : query.OrderBy(e => e.priority ?? 100),
            "is_active" or "isactive" => descending ? query.OrderByDescending(e => e.isActive) : query.OrderBy(e => e.isActive),
            _ => query.OrderBy(e => e.priority ?? 100).ThenBy(e => e.id),
        };

        var total = await query.CountAsync(cancellationToken);
        var entities = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new ParameterListResponseDto
        {
            Fields = fields,
            Rows = entities.Select(e => MapEmailProviderRow(e)).ToList(),
            KeyField = "id",
            Pagination = new PaginationInfo
            {
                PageNumber = page,
                PageSize = pageSize,
                TotalCount = total,
            },
        };
    }

    private async Task<Dictionary<string, string>?> GetEmailProviderAsync(string? key, CancellationToken cancellationToken = default)
    {
        var keyValues = DecodeKey(key);
        if (keyValues.Count != 1 || !int.TryParse(keyValues[0], out var id))
        {
            return null;
        }

        var entity = await _context.rf_email_provider
            .FirstOrDefaultAsync(e => e.id == id && e.isDeleted != true, cancellationToken);
        return entity == null ? null : MapEmailProviderRow(entity);
    }

    private async Task<BaseGeneralResponse> SaveEmailProviderAsync(ParameterSaveRequestDto request, CancellationToken cancellationToken = default)
    {
        try
        {
            var values = new Dictionary<string, string>(
                request.Values ?? new Dictionary<string, string>(),
                StringComparer.OrdinalIgnoreCase);
            var keyValues = DecodeKey(request.Key);
            var id = keyValues.Count == 1 && int.TryParse(keyValues[0], out var keyId)
                ? keyId
                : ParseIntValue(values.GetValueOrDefault("id"), 0);

            var existing = id > 0
                ? await _context.rf_email_provider.FirstOrDefaultAsync(e => e.id == id && e.isDeleted != true, cancellationToken)
                : null;
            if (id > 0 && existing == null)
            {
                return Fail("Email provider not found.");
            }

            var providerType = (values.GetValueOrDefault("provider_type") ?? string.Empty).Trim().ToUpperInvariant();
            if (providerType is not ("SMTP" or "GMAIL"))
            {
                return Fail("Provider type must be SMTP or GMAIL.");
            }

            var fromEmail = values.GetValueOrDefault("from_email")?.Trim();
            if (string.IsNullOrWhiteSpace(fromEmail))
            {
                return Fail("From email is required.");
            }

            var config = ReadEmailConfiguration(existing?.configuration_json);
            if (existing != null
                && !string.Equals(existing.provider_type, providerType, StringComparison.OrdinalIgnoreCase))
            {
                config.Clear();
            }

            var passPhrase = _configuration["Encryption:PassPhrase"];
            if (providerType == "SMTP")
            {
                var host = values.GetValueOrDefault("smtp_host")?.Trim();
                if (string.IsNullOrWhiteSpace(host))
                {
                    return Fail("SMTP host is required.");
                }

                var password = values.GetValueOrDefault("smtp_password");
                if (!string.IsNullOrWhiteSpace(password))
                {
                    password = SecretProtector.Protect(password, passPhrase);
                }
                else
                {
                    var existingPassword = GetEmailConfigValue(config, "password");
                    if (string.IsNullOrWhiteSpace(existingPassword))
                    {
                        return Fail("SMTP password is required.");
                    }

                    try
                    {
                        password = SecretProtector.Reencrypt(existingPassword, passPhrase);
                    }
                    catch (InvalidOperationException)
                    {
                        return Fail("Existing SMTP password could not be decrypted. Enter the password again.");
                    }
                }

                config["host"] = host;
                config["port"] = ParseIntValue(values.GetValueOrDefault("smtp_port"), 587).ToString(CultureInfo.InvariantCulture);
                config["enableSsl"] = ParseBooleanValue(values.GetValueOrDefault("smtp_ssl"), true).ToString().ToLowerInvariant();
                config["username"] = values.GetValueOrDefault("smtp_username")?.Trim() ?? string.Empty;
                config["password"] = password;
            }
            else
            {
                var clientId = values.GetValueOrDefault("gmail_client_id")?.Trim();
                var clientSecret = values.GetValueOrDefault("gmail_client_secret");
                var refreshToken = values.GetValueOrDefault("gmail_refresh_token");

                if (!string.IsNullOrWhiteSpace(clientSecret))
                {
                    clientSecret = SecretProtector.Protect(clientSecret, passPhrase);
                }
                else
                {
                    var existingClientSecret = GetEmailConfigValue(config, "clientSecret");
                    if (string.IsNullOrWhiteSpace(existingClientSecret))
                    {
                        return Fail("Gmail Client ID, Client Secret, and Refresh Token are required.");
                    }

                    try
                    {
                        clientSecret = SecretProtector.Reencrypt(existingClientSecret, passPhrase);
                    }
                    catch (InvalidOperationException)
                    {
                        return Fail("Existing Gmail client secret could not be decrypted. Enter the secret again.");
                    }
                }

                if (!string.IsNullOrWhiteSpace(refreshToken))
                {
                    refreshToken = SecretProtector.Protect(refreshToken, passPhrase);
                }
                else
                {
                    var existingRefreshToken = GetEmailConfigValue(config, "refreshToken");
                    if (string.IsNullOrWhiteSpace(existingRefreshToken))
                    {
                        return Fail("Gmail Client ID, Client Secret, and Refresh Token are required.");
                    }

                    try
                    {
                        refreshToken = SecretProtector.Reencrypt(existingRefreshToken, passPhrase);
                    }
                    catch (InvalidOperationException)
                    {
                        return Fail("Existing Gmail refresh token could not be decrypted. Enter the token again.");
                    }
                }

                if (string.IsNullOrWhiteSpace(clientId)
                    || string.IsNullOrWhiteSpace(clientSecret)
                    || string.IsNullOrWhiteSpace(refreshToken))
                {
                    return Fail("Gmail Client ID, Client Secret, and Refresh Token are required.");
                }

                config["clientId"] = clientId;
                config["clientSecret"] = clientSecret;
                config["refreshToken"] = refreshToken;
            }

            var actualValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["provider_type"] = providerType,
                ["provider_name"] = values.GetValueOrDefault("provider_name")?.Trim() ?? string.Empty,
                ["from_email"] = fromEmail,
                ["from_name"] = values.GetValueOrDefault("from_name")?.Trim() ?? string.Empty,
                ["priority"] = ParseIntValue(values.GetValueOrDefault("priority"), 100).ToString(CultureInfo.InvariantCulture),
                ["is_active"] = ParseBooleanValue(values.GetValueOrDefault("is_active"), true).ToString().ToLowerInvariant(),
                ["configuration_json"] = JsonSerializer.Serialize(config),
            };

            if (existing != null)
            {
                actualValues["id"] = existing.id.ToString(CultureInfo.InvariantCulture);
            }

            var encodedKey = existing == null
                ? string.Empty
                : EncodeKey(new[] { existing.id.ToString(CultureInfo.InvariantCulture) });
            if (existing != null && await HasPendingAsync(EmailProviderTable, encodedKey, cancellationToken))
            {
                return Fail("This parameter already has a pending request.");
            }

            var stagingKey = existing == null
                ? $"new:{providerType}:{fromEmail}"
                : encodedKey;
            var temporary = new tb_parameter_sytem_temporary
            {
                id = Guid.NewGuid(),
                table_name = EmailProviderTable,
                type = existing == null ? Const.ApprovalType.ADD : Const.ApprovalType.MODIFIED,
                created_by = Actor,
                created_date = DateTime.Now,
                key_value = StagingKey.Truncate(existing == null
                    ? $"{providerType}:{fromEmail}"
                    : existing.id.ToString(CultureInfo.InvariantCulture)),
                key_hash = StagingKey.ComputeHash(EmailProviderTable, stagingKey),
            };
            await _context.tb_parameter_sytem_temporary.AddAsync(temporary, cancellationToken);

            foreach (var pair in actualValues)
            {
                await _context.tb_parameter_sytem_temporary_detail.AddAsync(new tb_parameter_sytem_temporary_detail
                {
                    tb_parameter_sytem_temporary_id = temporary.id,
                    column_name = pair.Key,
                    value = pair.Value,
                    value_before = existing == null ? null : GetExistingEmailProviderValue(existing, pair.Key),
                }, cancellationToken);
            }

            foreach (var field in new[]
                     {
                         "smtp_host", "smtp_port", "smtp_ssl", "smtp_username", "smtp_password",
                         "gmail_client_id", "gmail_client_secret", "gmail_refresh_token",
                     })
            {
                await _context.tb_parameter_sytem_temporary_detail.AddAsync(new tb_parameter_sytem_temporary_detail
                {
                    tb_parameter_sytem_temporary_id = temporary.id,
                    column_name = field,
                    value = IsSensitiveParameterColumn(field) ? null : values.GetValueOrDefault(field),
                }, cancellationToken);
            }

            await _context.tb_parameter_sytem_temporary_detail.AddAsync(new tb_parameter_sytem_temporary_detail
            {
                tb_parameter_sytem_temporary_id = temporary.id,
                column_name = "__key",
                value = encodedKey,
            }, cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);
            return Success("Parameter request sent for approval.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (DbExceptionHelper.IsUniqueViolation(ex))
        {
            return Fail("This parameter already has a pending request.");
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            return Fail("Unable to process parameter request.");
        }
    }

    private async Task<BaseGeneralResponse> ApproveEmailProviderAsync(
        tb_parameter_sytem_temporary temporary,
        Dictionary<string, string?> details,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var now = DateTime.Now;
            var id = ParseIntValue(Get(details, "id"), 0);
            var entity = id > 0
                ? await _context.rf_email_provider.FirstOrDefaultAsync(e => e.id == id, cancellationToken)
                : null;

            if (temporary.type == Const.ApprovalType.DELETE)
            {
                if (entity == null)
                {
                    return Fail("Email provider not found.");
                }

                entity.isDeleted = true;
                entity.isActive = false;
                entity.deletedBy = Actor;
                entity.deletedDate = now;
            }
            else
            {
                if (temporary.type == Const.ApprovalType.MODIFIED && entity == null)
                {
                    return Fail("Email provider not found.");
                }

                var isNew = entity == null;
                entity ??= new rf_email_provider();
                if (isNew)
                {
                    await _context.rf_email_provider.AddAsync(entity, cancellationToken);
                }

                entity.provider_type = Get(details, "provider_type") ?? "NONE";
                entity.provider_name = Get(details, "provider_name");
                entity.from_email = Get(details, "from_email");
                entity.from_name = Get(details, "from_name");
                entity.priority = ParseIntValue(Get(details, "priority"), 100);
                entity.isActive = ParseBooleanValue(Get(details, "is_active"), true);
                entity.isDeleted = false;
                entity.configuration_json = Get(details, "configuration_json");

                if (temporary.type == Const.ApprovalType.ADD)
                {
                    entity.createdBy = temporary.created_by ?? Actor;
                    entity.createdDate = temporary.created_date;
                }
                else
                {
                    entity.modifiedBy = Actor;
                    entity.modifiedDate = now;
                }
            }

            return Success("Parameter approval applied.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            return Fail("Unable to process parameter request.");
        }
    }

    private static Dictionary<string, string> MapEmailProviderRow(rf_email_provider entity)
    {
        var config = ReadEmailConfiguration(entity.configuration_json);
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = entity.id.ToString(CultureInfo.InvariantCulture),
            ["provider_type"] = entity.provider_type,
            ["provider_name"] = entity.provider_name ?? string.Empty,
            ["from_email"] = entity.from_email ?? string.Empty,
            ["from_name"] = entity.from_name ?? string.Empty,
            ["priority"] = (entity.priority ?? 100).ToString(CultureInfo.InvariantCulture),
            ["is_active"] = (entity.isActive != false).ToString().ToLowerInvariant(),
            ["smtp_host"] = GetEmailConfigValue(config, "host") ?? string.Empty,
            ["smtp_port"] = GetEmailConfigValue(config, "port") ?? "587",
            ["smtp_ssl"] = (ParseBooleanValue(GetEmailConfigValue(config, "enableSsl"), true)).ToString().ToLowerInvariant(),
            ["smtp_username"] = GetEmailConfigValue(config, "username") ?? string.Empty,
            ["smtp_password"] = string.Empty,
            ["gmail_client_id"] = GetEmailConfigValue(config, "clientId") ?? string.Empty,
            ["gmail_client_secret"] = string.Empty,
            ["gmail_refresh_token"] = string.Empty,
            ["__key"] = EncodeKey(new[] { entity.id.ToString(CultureInfo.InvariantCulture) }),
        };
    }

    private static string? GetExistingEmailProviderValue(rf_email_provider entity, string column)
        => column switch
        {
            "provider_type" => entity.provider_type,
            "provider_name" => entity.provider_name,
            "from_email" => entity.from_email,
            "from_name" => entity.from_name,
            "priority" => (entity.priority ?? 100).ToString(CultureInfo.InvariantCulture),
            "is_active" => (entity.isActive != false).ToString().ToLowerInvariant(),
            "configuration_json" => entity.configuration_json,
            _ => null,
        };

    private static Dictionary<string, string> ReadEmailConfiguration(string? json)
    {
        var config = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return config;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                config[property.Name] = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString() ?? string.Empty
                    : property.Value.GetRawText();
            }
        }
        catch
        {
            return config;
        }

        return config;
    }

    private static string? GetEmailConfigValue(Dictionary<string, string> config, string key)
        => config.TryGetValue(key, out var value) ? value : null;

    private static int ParseIntValue(string? value, int fallback)
        => int.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var result)
            ? result
            : fallback;

    private static bool ParseBooleanValue(string? value, bool fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (value == "1")
        {
            return true;
        }

        return bool.TryParse(value, out var result) ? result : fallback;
    }

    public async Task<BaseGeneralResponse> SaveAsync(ParameterSaveRequestDto request, CancellationToken cancellationToken = default)
    {
        try
        {
            var valuesError = InputValidation.ValidateDictionary(request.Values);
            if (valuesError != null)
            {
                return Fail("Parameter values are invalid.");
            }

            var tableName = NormalizeTable(request.TableName);
            if (string.Equals(tableName, EmailProviderTable, StringComparison.OrdinalIgnoreCase))
            {
                return await SaveEmailProviderAsync(request, cancellationToken);
            }

            var fields = await GetFieldsAsync(tableName, cancellationToken);
            var keyFields = GetKeyFields(fields);
            var keyValues = DecodeKey(request.Key);
            var existing = keyValues.Count == keyFields.Count
                ? await GetAsync(tableName, request.Key, cancellationToken)
                : null;
            var isEdit = existing != null;
            var type = isEdit ? Const.ApprovalType.MODIFIED : Const.ApprovalType.ADD;
            var hasVersionColumn = isEdit && existing!.ContainsKey("__row_version");
            var currentVersion = hasVersionColumn ? existing!["__row_version"] : null;
            if (hasVersionColumn && !RowVersionToken.MatchesTokens(currentVersion, request.RowVersion))
            {
                throw new ConcurrencyConflictException();
            }

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < keyFields.Count; index++)
            {
                values[keyFields[index].FieldName] = keyValues.Count == keyFields.Count
                    ? keyValues[index]
                    : request.Values.GetValueOrDefault(keyFields[index].FieldName) ?? string.Empty;
            }

            foreach (var field in fields.Where(e => !e.IsKey))
            {
                values[field.FieldName] = request.Values.GetValueOrDefault(field.FieldName) ?? string.Empty;
            }

            foreach (var field in fields.Where(e => e.IsMandatory))
            {
                if (string.IsNullOrWhiteSpace(values.GetValueOrDefault(field.FieldName)))
                {
                    return Fail($"{field.FieldDesc ?? field.FieldName} is required.");
                }
            }

            var metadataError = ValidateMetadataValues(
                tableName,
                values.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value)));
            if (metadataError != null)
            {
                return Fail(metadataError);
            }

            var readableKey = string.Join(" / ", keyFields.Select(e => values.GetValueOrDefault(e.FieldName)));
            var encodedKey = EncodeKey(keyFields.Select(e => values.GetValueOrDefault(e.FieldName)).ToList());
            if (await HasPendingAsync(tableName, encodedKey, cancellationToken))
            {
                return Fail("This parameter already has a pending request.");
            }

            var temporary = new tb_parameter_sytem_temporary
            {
                id = Guid.NewGuid(),
                table_name = tableName,
                type = type,
                created_by = Actor,
                created_date = DateTime.Now,
                key_value = StagingKey.Truncate(readableKey),
                key_hash = StagingKey.ComputeHash(tableName, encodedKey),
            };
            await _context.tb_parameter_sytem_temporary.AddAsync(temporary, cancellationToken);

            foreach (var field in fields)
            {
                await _context.tb_parameter_sytem_temporary_detail.AddAsync(new tb_parameter_sytem_temporary_detail
                {
                    tb_parameter_sytem_temporary_id = temporary.id,
                    column_name = field.FieldName,
                    value = values.GetValueOrDefault(field.FieldName),
                    value_before = existing?.GetValueOrDefault(field.FieldName),
                }, cancellationToken);
            }

            await _context.tb_parameter_sytem_temporary_detail.AddAsync(new tb_parameter_sytem_temporary_detail
            {
                tb_parameter_sytem_temporary_id = temporary.id,
                column_name = "__key",
                value = encodedKey,
            }, cancellationToken);
            if (hasVersionColumn)
            {
                await _context.tb_parameter_sytem_temporary_detail.AddAsync(new tb_parameter_sytem_temporary_detail
                {
                    tb_parameter_sytem_temporary_id = temporary.id,
                    column_name = "__expected_row_version",
                    value = currentVersion,
                }, cancellationToken);
            }

            await _context.SaveChangesAsync(cancellationToken);
            return Success("Parameter request sent for approval.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ConcurrencyConflictException)
        {
            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw;
        }
        catch (Exception ex) when (DbExceptionHelper.IsUniqueViolation(ex))
        {
            return Fail("This parameter already has a pending request.");
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            return Fail("Unable to process parameter request.");
        }
    }

    public async Task<BaseGeneralResponse> DeleteAsync(string tableName, string? key, CancellationToken cancellationToken = default)
    {
        try
        {
            tableName = NormalizeTable(tableName);
            var fields = await GetFieldsAsync(tableName, cancellationToken);
            var keyFields = GetKeyFields(fields);
            var keyValues = DecodeKey(key);
            var existing = await GetAsync(tableName, key, cancellationToken);
            if (existing == null || keyValues.Count != keyFields.Count)
            {
                return Fail("Parameter not found.");
            }

            if (await HasPendingAsync(tableName, key ?? string.Empty, cancellationToken))
            {
                return Fail("This parameter already has a pending request.");
            }

            var temporary = new tb_parameter_sytem_temporary
            {
                id = Guid.NewGuid(),
                table_name = tableName,
                type = Const.ApprovalType.DELETE,
                created_by = Actor,
                created_date = DateTime.Now,
                key_value = StagingKey.Truncate(string.Join(" / ", keyValues)),
                key_hash = StagingKey.ComputeHash(tableName, key ?? string.Empty),
            };
            await _context.tb_parameter_sytem_temporary.AddAsync(temporary, cancellationToken);

            for (var index = 0; index < keyFields.Count; index++)
            {
                await _context.tb_parameter_sytem_temporary_detail.AddAsync(new tb_parameter_sytem_temporary_detail
                {
                    tb_parameter_sytem_temporary_id = temporary.id,
                    column_name = keyFields[index].FieldName,
                    value = keyValues[index],
                }, cancellationToken);
            }

            await _context.tb_parameter_sytem_temporary_detail.AddAsync(new tb_parameter_sytem_temporary_detail
            {
                tb_parameter_sytem_temporary_id = temporary.id,
                column_name = "__key",
                value = key,
            }, cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);
            return Success("Parameter deletion request sent for approval.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ConcurrencyConflictException)
        {
            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw;
        }
        catch (Exception ex) when (DbExceptionHelper.IsUniqueViolation(ex))
        {
            return Fail("This parameter already has a pending request.");
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            return Fail("Unable to process parameter request.");
        }
    }

    public async Task<GeneralListResponseDto<ParameterPendingListItemDto>> GetPendingAsync(ParameterPendingRequestDto request, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, request.PageNumber);
        var pageSize = request.PageSize <= 0 ? 10 : Math.Min(request.PageSize, 200);
        var search = string.IsNullOrWhiteSpace(request.SearchTerm) ? null : request.SearchTerm.Trim();
        if (search is { Length: > 200 })
        {
            search = search[..200];
        }

        var tableFilter = string.IsNullOrWhiteSpace(request.TableName)
            ? null
            : NormalizeTable(request.TableName);
        var descending = string.Equals(request.SortDirection, "desc", StringComparison.OrdinalIgnoreCase);
        var allowedList = string.Join(", ", AllowedTableNames.Select(name => $"N'{name}'"));
        var tableFilterSql = tableFilter == null ? string.Empty : " AND t.table_name = @tableName";
        var cte = $"""
            ;WITH Pending AS (
                SELECT t.id, t.table_name, t.type, t.created_by, t.created_date,
                       COALESCE(NULLIF(t.key_value, N''), kd.value) AS key_raw,
                       imp_target.value AS import_target,
                       imp_file.value AS import_file,
                       imp_summary.value AS import_summary,
                       u.full_name AS requester_name,
                       s.summary AS summary_text
                FROM dbo.tb_parameter_sytem_temporary t
                LEFT JOIN dbo.tb_parameter_sytem_temporary_detail kd
                    ON kd.tb_parameter_sytem_temporary_id = t.id AND kd.column_name = N'__key'
                LEFT JOIN dbo.tb_parameter_sytem_temporary_detail imp_target
                    ON imp_target.tb_parameter_sytem_temporary_id = t.id AND imp_target.column_name = N'__target'
                LEFT JOIN dbo.tb_parameter_sytem_temporary_detail imp_file
                    ON imp_file.tb_parameter_sytem_temporary_id = t.id AND imp_file.column_name = N'__file_name'
                LEFT JOIN dbo.tb_parameter_sytem_temporary_detail imp_summary
                    ON imp_summary.tb_parameter_sytem_temporary_id = t.id AND imp_summary.column_name = N'__summary'
                LEFT JOIN dbo.um_user_app u ON u.user_id = t.created_by
                OUTER APPLY (
                    SELECT STRING_AGG(x.part, N', ') WITHIN GROUP (ORDER BY x.column_name) AS summary
                    FROM (
                        SELECT TOP (3) d.column_name, CONCAT(d.column_name, N'=', ISNULL(d.value, N'')) AS part
                        FROM dbo.tb_parameter_sytem_temporary_detail d
                        WHERE d.tb_parameter_sytem_temporary_id = t.id
                          AND d.column_name <> N'__key'
                          AND d.column_name <> N'__expected_row_version'
                          AND d.column_name NOT IN (N'approval_type_id', N'approved_by', N'approved_date', N'created_by', N'created_date', N'modified_by', N'modified_date', N'deleted_by', N'deleted_date', N'status_approval')
                          AND d.column_name <> N'configuration_json'
                          AND LOWER(d.column_name) NOT LIKE N'%password%'
                          AND LOWER(d.column_name) NOT LIKE N'%secret%'
                          AND LOWER(d.column_name) NOT LIKE N'%refresh_token%'
                        ORDER BY d.column_name
                    ) x
                ) s
                WHERE t.table_name IS NOT NULL
                  AND t.table_name IN ({allowedList})
                  AND t.type IN (N'A', N'M', N'D'){tableFilterSql}
            ),
            Filtered AS (
                SELECT p.*,
                       CASE WHEN p.table_name = N'__import__' THEN COALESCE(p.import_target, N'import') ELSE p.table_name END AS display_table,
                       CASE WHEN p.table_name = N'__import__' THEN COALESCE(p.import_file, p.key_raw) ELSE p.key_raw END AS display_key,
                       CASE WHEN p.table_name = N'__import__' THEN p.import_summary ELSE p.summary_text END AS display_summary
                FROM Pending p
            )
            """;

        var searchFilter = "(@search IS NULL OR display_table LIKE @search ESCAPE '\\' OR display_key LIKE @search ESCAPE '\\' OR display_summary LIKE @search ESCAPE '\\' OR requester_name LIKE @search ESCAPE '\\')";
        var orderBy = (request.SortColumn ?? string.Empty).ToLowerInvariant() switch
        {
            "keyvalue" => $"display_key {(descending ? "DESC" : "ASC")}",
            "tablename" => $"display_table {(descending ? "DESC" : "ASC")}",
            "summary" => $"display_summary {(descending ? "DESC" : "ASC")}",
            "requesterfullname" => $"requester_name {(descending ? "DESC" : "ASC")}",
            "createddate" => $"created_date {(descending ? "DESC" : "ASC")}",
            _ => $"display_table {(descending ? "DESC" : "ASC")}",
        };
        var tieBreaker = orderBy.Contains("created_date", StringComparison.OrdinalIgnoreCase)
            ? "id"
            : "created_date DESC, id";

        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);

        int total;
        await using (var countCommand = new SqlCommand(
                         $"{cte} SELECT COUNT(*) FROM Filtered WHERE {searchFilter}",
                         connection))
        {
            AddPendingParameters(countCommand, tableFilter, search);
            total = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }

        var pageRows = new List<(Guid Id, string? TableName, string? Type, string? CreatedBy, DateTime? CreatedDate, string? RequesterName)>();
        if (total > 0)
        {
            await using var command = new SqlCommand(
                $"{cte} SELECT id, table_name, type, created_by, created_date, requester_name " +
                $"FROM Filtered WHERE {searchFilter} " +
                $"ORDER BY {orderBy}, {tieBreaker} OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY",
                connection);
            AddPendingParameters(command, tableFilter, search);
            command.Parameters.AddWithValue("@offset", (page - 1) * pageSize);
            command.Parameters.AddWithValue("@pageSize", pageSize);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                pageRows.Add((
                    reader.GetGuid(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetDateTime(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
            }
        }

        var details = await LoadDetailsAsync(pageRows.Select(e => e.Id), cancellationToken);
        var data = pageRows.Select(row =>
        {
            var values = details.GetValueOrDefault(row.Id) ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var key = Get(values, "__key");
            var isImport = string.Equals(row.TableName, "__import__", StringComparison.OrdinalIgnoreCase);
            var keyValue = isImport
                ? Get(values, "__file_name") ?? key
                : string.Join(" / ", DecodeKey(key));
            var summary = isImport
                ? Get(values, "__summary")
                : string.Join(", ", values
                    .Where(e => !e.Key.Equals("__key", StringComparison.OrdinalIgnoreCase)
                                && !e.Key.Equals("__expected_row_version", StringComparison.OrdinalIgnoreCase)
                                && !IsAuditDetail(e.Key)
                                && !IsSensitiveParameterColumn(e.Key))
                    .Take(3)
                    .Select(e => $"{e.Key}={e.Value}"));
            return new ParameterPendingListItemDto
            {
                Id = row.Id,
                TableName = isImport ? Get(values, "__target") ?? "import" : row.TableName ?? string.Empty,
                Type = isImport ? "Import" : TypeLabel(row.Type),
                KeyValue = keyValue,
                Summary = summary,
                RequesterFullName = row.RequesterName ?? row.CreatedBy,
                CreatedDate = row.CreatedDate,
            };
        }).ToList();

        return new GeneralListResponseDto<ParameterPendingListItemDto>
        {
            Data = data,
            TotalCount = total,
        };
    }

    private static void AddPendingParameters(SqlCommand command, string? tableFilter, string? search)
    {
        if (tableFilter != null)
        {
            command.Parameters.AddWithValue("@tableName", tableFilter);
        }

        command.Parameters.AddWithValue("@search", search == null ? DBNull.Value : $"%{EscapeLike(search)}%");
    }

    private static string EscapeLike(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal);

    public async Task<BaseGeneralResponse> ApproveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var temporary = await _context.tb_parameter_sytem_temporary
                .FromSqlInterpolated($"SELECT * FROM [dbo].[tb_parameter_sytem_temporary] WITH (UPDLOCK, ROWLOCK) WHERE [id] = {id}")
                .FirstOrDefaultAsync(cancellationToken);
            if (temporary == null || string.IsNullOrWhiteSpace(temporary.table_name))
            {
                return Fail("Pending request not found.");
            }

            var fourEyes = await ValidateFourEyesAsync(temporary, cancellationToken);
            if (fourEyes != null)
            {
                return fourEyes;
            }

            var selfAction = string.Equals(Actor, temporary.created_by, StringComparison.OrdinalIgnoreCase);
            var tableName = NormalizeTable(temporary.table_name);
            var details = await LoadDetailsAsync(id, cancellationToken);
            var metadataError = ValidateMetadataValues(tableName, details);
            if (metadataError != null)
            {
                return Fail(metadataError);
            }

            if (tableName == "__import__")
            {
                var importError = ValidateImportTable(Get(details, "__target"));
                if (importError != null)
                {
                    return Fail(importError);
                }
            }

            BaseGeneralResponse result;
            if (string.Equals(tableName, EmailProviderTable, StringComparison.OrdinalIgnoreCase))
            {
                result = await ApproveEmailProviderAsync(temporary, details, cancellationToken);
            }
            else if (tableName == "__import__" && details.ContainsKey("__import"))
            {
                result = await ApproveImportAsync(temporary, details, cancellationToken);
            }
            else if (tableName == "tb_screen_menu" && details.ContainsKey("screen.id"))
            {
                result = await ApproveScreenMenuAsync(temporary, details, cancellationToken);
            }
            else
            {
                result = await ApplyGenericParameterAsync(temporary, tableName, details, cancellationToken);
            }

            if (!result.Success)
            {
                return result;
            }

            await RemoveTemporaryAsync(temporary, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await AuditAsync(
                "ParameterApproval",
                "APPROVE",
                $"{tableName} approved ({TypeLabel(temporary.type)}).{SelfAuditSuffix(selfAction)}");
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ConcurrencyConflictException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            await transaction.RollbackAsync(CancellationToken.None);
            return Fail("Parameter approval failed.");
        }
    }

    private async Task<BaseGeneralResponse> ApplyGenericParameterAsync(
        tb_parameter_sytem_temporary temporary,
        string tableName,
        Dictionary<string, string?> details,
        CancellationToken cancellationToken = default)
    {
        var fields = await GetFieldsAsync(tableName, cancellationToken);
        var keyFields = GetKeyFields(fields);
        var keyValues = keyFields.Select(e => Get(details, e.FieldName)).ToList();
        if (keyValues.Any(string.IsNullOrWhiteSpace))
        {
            return Fail("Key payload is missing.");
        }

        var connection = (SqlConnection)_context.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var sqlTransaction = (SqlTransaction?)_context.Database.CurrentTransaction?.GetDbTransaction();
        var columns = await GetTableColumnsAsync(connection, sqlTransaction, tableName, cancellationToken);
        var now = DateTime.Now;
        byte[]? expectedRowVersion = null;
        var expectedVersionToken = Get(details, "__expected_row_version");
        if (columns.Contains("row_version") && !string.IsNullOrWhiteSpace(expectedVersionToken))
        {
            expectedRowVersion = RowVersionToken.Parse(expectedVersionToken)
                ?? throw new ConcurrencyConflictException();
        }

        if (temporary.type == Const.ApprovalType.DELETE)
        {
            var where = string.Join(" AND ", keyFields.Select((field, index) => $"{Quote(field.FieldName)} = @k{index}"));
            if (expectedRowVersion != null)
            {
                where += " AND [row_version] = @expectedRowVersion";
            }

            var command = new SqlCommand { Connection = connection, Transaction = sqlTransaction };
            if (columns.Contains("is_deleted"))
            {
                var deleteSets = new List<string> { "[is_deleted] = 1" };
                if (columns.Contains("is_active")) deleteSets.Add("[is_active] = 0");
                if (columns.Contains("status_approval")) deleteSets.Add("[status_approval] = @approved");
                if (columns.Contains("deleted_by")) deleteSets.Add("[deleted_by] = @actor");
                if (columns.Contains("deleted_date")) deleteSets.Add("[deleted_date] = @now");
                if (columns.Contains("approved_by")) deleteSets.Add("[approved_by] = @actor");
                if (columns.Contains("approved_date")) deleteSets.Add("[approved_date] = @now");
                command.CommandText = $"UPDATE [dbo].{Quote(tableName)} SET {string.Join(", ", deleteSets)} WHERE {where}";
                command.Parameters.AddWithValue("@approved", Const.StatusApproval.APPROVED);
                command.Parameters.AddWithValue("@actor", Actor);
                command.Parameters.AddWithValue("@now", now);
            }
            else
            {
                command.CommandText = $"DELETE FROM [dbo].{Quote(tableName)} WHERE {where}";
            }

            for (var index = 0; index < keyFields.Count; index++)
            {
                command.Parameters.AddWithValue($"@k{index}", ParseParameter(keyValues[index], keyFields[index].FieldType));
            }

            if (expectedRowVersion != null)
            {
                command.Parameters.Add("@expectedRowVersion", SqlDbType.Timestamp).Value = expectedRowVersion;
            }

            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                if (expectedRowVersion != null
                    && await ParameterRowExistsAsync(connection, sqlTransaction, tableName, keyFields, keyValues, cancellationToken))
                {
                    throw new ConcurrencyConflictException();
                }

                return Fail("Parameter not found.");
            }

            return Success("Parameter approval applied.");
        }

        var values = fields.ToDictionary(e => e.FieldName, e => Get(details, e.FieldName), StringComparer.OrdinalIgnoreCase);
        if (temporary.type == Const.ApprovalType.ADD)
        {
            var insertColumns = new List<string>();
            var insertParameters = new List<string>();
            var command = new SqlCommand { Connection = connection, Transaction = sqlTransaction };

            foreach (var field in fields.Where(e => columns.Contains(e.FieldName)))
            {
                insertColumns.Add(Quote(field.FieldName));
                insertParameters.Add($"@p{insertColumns.Count - 1}");
                var parameter = command.Parameters.AddWithValue($"@p{insertColumns.Count - 1}", ParseParameter(values.GetValueOrDefault(field.FieldName), field.FieldType));
                parameter.IsNullable = true;
            }

            AddAuditInsertColumns(columns, command, insertColumns, insertParameters, now);
            command.CommandText = $"INSERT INTO [dbo].{Quote(tableName)} ({string.Join(", ", insertColumns)}) VALUES ({string.Join(", ", insertParameters)})";
            await command.ExecuteNonQueryAsync(cancellationToken);
            return Success("Parameter approval applied.");
        }

        var sets = new List<string>();
        var updateCommand = new SqlCommand { Connection = connection, Transaction = sqlTransaction };
        foreach (var field in fields.Where(e => !e.IsKey && columns.Contains(e.FieldName)))
        {
            sets.Add($"{Quote(field.FieldName)} = @p{sets.Count}");
            var parameter = updateCommand.Parameters.AddWithValue($"@p{sets.Count - 1}", ParseParameter(values.GetValueOrDefault(field.FieldName), field.FieldType));
            parameter.IsNullable = true;
        }

        AddAuditUpdateColumns(columns, updateCommand, sets, now);
        var updateWhere = string.Join(" AND ", keyFields.Select((field, index) => $"{Quote(field.FieldName)} = @k{index}"));
        if (expectedRowVersion != null)
        {
            updateWhere += " AND [row_version] = @expectedRowVersion";
        }

        updateCommand.CommandText = $"UPDATE [dbo].{Quote(tableName)} SET {string.Join(", ", sets)} WHERE {updateWhere}";
        for (var index = 0; index < keyFields.Count; index++)
        {
            updateCommand.Parameters.AddWithValue($"@k{index}", ParseParameter(keyValues[index], keyFields[index].FieldType));
        }
        if (expectedRowVersion != null)
        {
            updateCommand.Parameters.Add("@expectedRowVersion", SqlDbType.Timestamp).Value = expectedRowVersion;
        }

        if (await updateCommand.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            if (expectedRowVersion != null
                && await ParameterRowExistsAsync(connection, sqlTransaction, tableName, keyFields, keyValues, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }

            return Fail("Parameter not found.");
        }

        return Success("Parameter approval applied.");
    }

    public async Task<BaseGeneralResponse> RejectAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var temporary = await _context.tb_parameter_sytem_temporary
                .FromSqlInterpolated($"SELECT * FROM [dbo].[tb_parameter_sytem_temporary] WITH (UPDLOCK, ROWLOCK) WHERE [id] = {id}")
                .FirstOrDefaultAsync(cancellationToken);
            if (temporary == null)
            {
                return Fail("Pending request not found.");
            }

            var fourEyes = await ValidateFourEyesAsync(temporary, cancellationToken);
            if (fourEyes != null)
            {
                return fourEyes;
            }

            var selfAction = string.Equals(Actor, temporary.created_by, StringComparison.OrdinalIgnoreCase);
            await RemoveTemporaryAsync(temporary, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await AuditAsync(
                "ParameterApproval",
                "REJECT",
                $"{temporary.table_name} rejected ({TypeLabel(temporary.type)}).{SelfAuditSuffix(selfAction)}");
            return Success("Parameter request rejected.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ConcurrencyConflictException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            await transaction.RollbackAsync(CancellationToken.None);
            return Fail("Parameter request could not be rejected.");
        }
    }

    private async Task<List<ParameterFieldDto>> IntrospectFieldsAsync(string tableName, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(_context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);

        var command = new SqlCommand(
            "SELECT COLUMN_NAME, DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @table ORDER BY ORDINAL_POSITION", connection);
        command.Parameters.AddWithValue("@table", tableName);

        var fields = new List<ParameterFieldDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var name = reader.GetString(0);
            var type = MapSqlType(reader.GetString(1));
            fields.Add(new ParameterFieldDto
            {
                FieldId = name,
                FieldDesc = name,
                FieldType = type,
                FieldKey = fields.Count == 0,
                OrderSeq = fields.Count + 1,
            });
        }

        return ApplyFieldIds(fields, tableName);
    }

    private static List<ParameterFieldDto> ApplyFieldIds(List<ParameterFieldDto> fields, string tableName)
    {
        var tableId = ParameterReference.Encode(tableName);
        foreach (var field in fields)
        {
            field.FieldId = ParameterReference.Encode(field.FieldId);
            field.Id = tableId;
        }

        return fields;
    }

    private async Task<HashSet<string>> GetTableColumnsAsync(SqlConnection connection, SqlTransaction? transaction, string tableName, CancellationToken cancellationToken = default)
    {        var command = new SqlCommand(
            "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @table", connection, transaction);
        command.Parameters.AddWithValue("@table", tableName);
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private static async Task<bool> HasColumnAsync(SqlConnection connection, string tableName, string columnName, CancellationToken cancellationToken = default)
    {
        var command = new SqlCommand(
            "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @table AND COLUMN_NAME = @column", connection);
        command.Parameters.AddWithValue("@table", tableName);
        command.Parameters.AddWithValue("@column", columnName);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) > 0;
    }

    private void AddAuditInsertColumns(HashSet<string> columns, SqlCommand command, List<string> insertColumns, List<string> insertParameters, DateTime now)    {
        AddInsertColumn(columns, command, insertColumns, insertParameters, "created_by", Actor);
        AddInsertColumn(columns, command, insertColumns, insertParameters, "created_date", now);
        AddInsertColumn(columns, command, insertColumns, insertParameters, "status_approval", Const.StatusApproval.APPROVED);
        AddInsertColumn(columns, command, insertColumns, insertParameters, "is_active", true);
        AddInsertColumn(columns, command, insertColumns, insertParameters, "is_deleted", false);
        AddInsertColumn(columns, command, insertColumns, insertParameters, "is_locked", false);
        AddInsertColumn(columns, command, insertColumns, insertParameters, "is_default", false);
        AddInsertColumn(columns, command, insertColumns, insertParameters, "approved_by", Actor);
        AddInsertColumn(columns, command, insertColumns, insertParameters, "approved_date", now);
        AddInsertColumn(columns, command, insertColumns, insertParameters, "approval_type_id", Const.ApprovalType.ADD);
    }

    private static void AddInsertColumn(HashSet<string> columns, SqlCommand command, List<string> insertColumns, List<string> insertParameters, string column, object value)
    {
        if (!columns.Contains(column) || insertColumns.Any(e => e.Trim('[', ']').Equals(column, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        insertColumns.Add($"[{column}]");
        insertParameters.Add($"@a{insertParameters.Count}");
        command.Parameters.AddWithValue($"@a{insertParameters.Count - 1}", value);
    }

    private void AddAuditUpdateColumns(HashSet<string> columns, SqlCommand command, List<string> sets, DateTime now)
    {
        AddUpdateColumn(columns, command, sets, "modified_by", Actor);
        AddUpdateColumn(columns, command, sets, "modified_date", now);
        AddUpdateColumn(columns, command, sets, "status_approval", Const.StatusApproval.APPROVED);
        AddUpdateColumn(columns, command, sets, "approved_by", Actor);
        AddUpdateColumn(columns, command, sets, "approved_date", now);
    }

    private static void AddUpdateColumn(HashSet<string> columns, SqlCommand command, List<string> sets, string column, object value)
    {
        if (!columns.Contains(column) || sets.Any(e => e.StartsWith($"[{column}]", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        sets.Add($"[{column}] = @a{sets.Count}");
        command.Parameters.AddWithValue($"@a{sets.Count - 1}", value);
    }

    private async Task<BaseGeneralResponse> ApproveImportAsync(
        tb_parameter_sytem_temporary temporary,
        Dictionary<string, string?> details,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var targetTable = Get(details, "__target")?.Trim() ?? string.Empty;
            if (!Regex.IsMatch(targetTable, "^[A-Za-z_][A-Za-z0-9_]*$"))
            {
                return Fail("Import target table is invalid.");
            }

            var columns = JsonSerializer.Deserialize<List<string>>(Get(details, "__columns") ?? "[]") ?? new List<string>();
            var rows = JsonSerializer.Deserialize<List<List<string?>>>(Get(details, "__rows") ?? "[]") ?? new List<List<string?>>();
            if (columns.Count == 0 || rows.Count == 0)
            {
                return Fail("Import staging payload is empty.");
            }

            if (columns.Any(e => !Regex.IsMatch(e, "^[A-Za-z_][A-Za-z0-9_]*$")))
            {
                return Fail("Import staging contains an invalid column.");
            }

            if (rows.Any(row => row.Count != columns.Count))
            {
                return Fail("Import staging row/column count mismatch.");
            }

            var connection = (SqlConnection)_context.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(cancellationToken);
            }

            var sqlTransaction = (SqlTransaction?)_context.Database.CurrentTransaction?.GetDbTransaction();
            var commandTimeout = Math.Clamp(
                _configuration.GetValue<int?>("Dynamic:CommandTimeoutSeconds") ?? 120,
                5,
                600);
            var knownColumns = await ImportExecutionHelper.GetTableColumnsAsync(
                connection,
                sqlTransaction,
                targetTable,
                commandTimeout,
                cancellationToken);
            if (knownColumns.Count == 0)
            {
                return Fail("Import target table was not found.");
            }

            var unknownColumn = columns.FirstOrDefault(e => !knownColumns.Contains(e));
            if (unknownColumn != null)
            {
                return Fail($"Target column '{unknownColumn}' was not found in {targetTable}.");
            }

            var keyColumns = await ImportExecutionHelper.GetKeyColumnsAsync(
                connection,
                sqlTransaction,
                targetTable,
                commandTimeout,
                cancellationToken);
            var useUpsert = ImportExecutionHelper.ShouldUseUpsert(keyColumns, columns);
            var imported = await ImportExecutionHelper.ExecuteRowsAsync(
                connection,
                sqlTransaction,
                targetTable,
                columns,
                rows,
                keyColumns,
                useUpsert,
                commandTimeout,
                cancellationToken);
            return Success($"{imported} row(s) imported into {targetTable}.");
        }
        catch (Exception ex) when (DbExceptionHelper.IsUniqueViolation(ex))
        {
            await LogErrorAsync(ex);
            return Fail("Import contains duplicate key data.");
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            return Fail("Import approval failed.");
        }
    }

    private async Task<BaseGeneralResponse> ApproveScreenMenuAsync(
        tb_parameter_sytem_temporary temporary,
        Dictionary<string, string?> details,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var now = DateTime.Now;
            var actor = Actor;
            var screenId = Get(details, "screen.id");
            if (string.IsNullOrWhiteSpace(screenId))
            {
                return Fail("Screen id is missing.");
            }

            var childId = Get(details, "child.screen_menu_child_id");
            if (!string.IsNullOrWhiteSpace(childId))
            {
                var child = await _context.tb_screen_menu_child
                    .FirstOrDefaultAsync(e => e.screen_menu_child_id == childId, cancellationToken);
                if (child == null)
                {
                    child = new tb_screen_menu_child
                    {
                        screen_menu_child_id = childId,
                        createdBy = temporary.created_by,
                        createdDate = temporary.created_date,
                    };
                    await _context.tb_screen_menu_child.AddAsync(child, cancellationToken);
                }

                child.description = Get(details, "child.description");
                child.type = Get(details, "child.type");
                child.url_action = Get(details, "child.url_action");
                child.url_action_param = Get(details, "child.url_action_param");
                child.modal_field = Get(details, "child.modal_field");
                child.modal_detail_field_query = Get(details, "child.modal_detail_field_query");
                child.modal_detail_field_query_param = Get(details, "child.modal_detail_field_query_param");
                child.modal_save_process_query = Get(details, "child.modal_save_process_query");
                child.modal_save_process_query_param = Get(details, "child.modal_save_process_query_param");
                child.isActive = ParseBool(Get(details, "child.is_active"));
                child.isDeleted = false;
                child.modifiedBy = actor;
                child.modifiedDate = now;
            }

            var importId = Get(details, "import.screen_menu_import_excel_process_id");
            if (!string.IsNullOrWhiteSpace(importId))
            {
                var import = await _context.tb_screen_menu_import_excel_process
                    .FirstOrDefaultAsync(e => e.screen_menu_import_excel_process_id == importId, cancellationToken);
                if (import == null)
                {
                    import = new tb_screen_menu_import_excel_process
                    {
                        screen_menu_import_excel_process_id = importId,
                        createdBy = temporary.created_by,
                        createdDate = temporary.created_date,
                    };
                    await _context.tb_screen_menu_import_excel_process.AddAsync(import, cancellationToken);
                }

                import.description = Get(details, "import.description");
                import.table_name = Get(details, "import.table_name");
                import.field_input = Get(details, "import.field_input");
                import.with_approval = ParseBool(Get(details, "import.with_approval"));
                import.isActive = ParseBool(Get(details, "import.is_active"));
                import.isDeleted = false;
                import.modifiedBy = actor;
                import.modifiedDate = now;
            }

            var screen = await _context.tb_screen_menu.FirstOrDefaultAsync(e => e.id == screenId, cancellationToken);
            var expectedVersion = Get(details, "__expected_row_version");
            if (!string.IsNullOrWhiteSpace(expectedVersion)
                && (screen == null || !RowVersionToken.Matches(screen.row_version, expectedVersion)))
            {
                throw new ConcurrencyConflictException();
            }

            if (screen == null)
            {
                screen = new tb_screen_menu
                {
                    id = screenId,
                    createdBy = temporary.created_by,
                    createdDate = temporary.created_date,
                };
                await _context.tb_screen_menu.AddAsync(screen, cancellationToken);
            }

            screen.description = Get(details, "screen.description");
            screen.has_button_load = ParseBool(Get(details, "screen.has_button_load"));
            screen.has_button_process = ParseBool(Get(details, "screen.has_button_process"));
            screen.has_button_generate_txt = ParseBool(Get(details, "screen.has_button_generate_txt"));
            screen.has_button_export_excel = ParseBool(Get(details, "screen.has_button_export_excel"));
            screen.has_button_add = ParseBool(Get(details, "screen.has_button_add"));
            screen.has_button_delete = ParseBool(Get(details, "screen.has_button_delete"));
            screen.has_action_row = ParseBool(Get(details, "screen.has_action_row"));
            screen.has_button_import_excel = ParseBool(Get(details, "screen.has_button_import_excel"));
            screen.field_filter = Get(details, "screen.field_filter");
            screen.query_load = Get(details, "screen.query_load");
            screen.query_load_param = Get(details, "screen.query_load_param");
            screen.query_process = Get(details, "screen.query_process");
            screen.query_process_param = Get(details, "screen.query_process_param");
            screen.query_export_txt = Get(details, "screen.query_export_txt");
            screen.query_export_txt_param = Get(details, "screen.query_export_txt_param");
            screen.query_delete = Get(details, "screen.query_delete");
            screen.query_delete_param = Get(details, "screen.query_delete_param");
            screen.screen_menu_child_id = childId;
            screen.screen_menu_import_excel_process_id = importId;
            screen.isActive = ParseBool(Get(details, "screen.is_active"));
            screen.isDeleted = false;
            screen.statusApproval = Const.StatusApproval.APPROVED;
            screen.approvedBy = actor;
            screen.approvedDate = now;
            screen.modifiedBy = temporary.created_by;
            screen.modifiedDate = temporary.created_date;

            return Success("Screen menu approval applied.");
        }
        catch (ConcurrencyConflictException)
        {
            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogErrorAsync(ex);
            return Fail("Unable to process parameter request.");
        }
    }

    private static bool ParseBool(string? value)
        => value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private async Task<bool> HasPendingAsync(string tableName, string key, CancellationToken cancellationToken = default)
        => await (from temporary in _context.tb_parameter_sytem_temporary
                  join detail in _context.tb_parameter_sytem_temporary_detail
                      on temporary.id equals detail.tb_parameter_sytem_temporary_id
                  where temporary.table_name == tableName
                        && (temporary.type == Const.ApprovalType.ADD
                            || temporary.type == Const.ApprovalType.MODIFIED
                            || temporary.type == Const.ApprovalType.DELETE)
                        && detail.column_name == "__key"
                        && detail.value == key
                  select temporary.id).AnyAsync(cancellationToken);

    private async Task<Dictionary<Guid, Dictionary<string, string?>>> LoadDetailsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var idList = ids.ToList();
        var rows = await _context.tb_parameter_sytem_temporary_detail
            .Where(e => idList.Contains(e.tb_parameter_sytem_temporary_id))
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(e => e.tb_parameter_sytem_temporary_id)
            .ToDictionary(
                e => e.Key,
                e => e.ToDictionary(x => x.column_name, x => x.value, StringComparer.OrdinalIgnoreCase));
    }

    private async Task<Dictionary<string, string?>> LoadDetailsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var rows = await _context.tb_parameter_sytem_temporary_detail
            .Where(e => e.tb_parameter_sytem_temporary_id == id)
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(e => e.column_name, e => e.value, StringComparer.OrdinalIgnoreCase);
    }

    private async Task RemoveTemporaryAsync(tb_parameter_sytem_temporary temporary, CancellationToken cancellationToken = default)
    {
        var details = await _context.tb_parameter_sytem_temporary_detail
            .Where(e => e.tb_parameter_sytem_temporary_id == temporary.id)
            .ToListAsync(cancellationToken);
        _context.tb_parameter_sytem_temporary_detail.RemoveRange(details);
        _context.tb_parameter_sytem_temporary.Remove(temporary);
    }

    private async Task AuditAsync(string entity, string action, string message)
    {
        try
        {
            _audit.tb_log.Add(new tb_log
            {
                entity = entity,
                log_type = action,
                log_msg = message.Length > 4000 ? message[..4000] : message,
                created_by = Actor,
                created_date = DateTime.Now,
            });
            await _audit.SaveChangesAsync();
        }
        catch
        {
            // Auditing must not block an approved transaction.
        }
    }

    private async Task<bool> ParameterRowExistsAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        string tableName,
        List<ParameterFieldDto> keyFields,
        List<string?> keyValues,
        CancellationToken cancellationToken)
    {
        var where = string.Join(" AND ", keyFields.Select((field, index) => $"{Quote(field.FieldName)} = @k{index}"));
        await using var command = new SqlCommand(
            $"SELECT COUNT(*) FROM [dbo].{Quote(tableName)} WHERE {where}",
            connection,
            transaction);
        for (var index = 0; index < keyFields.Count; index++)
        {
            command.Parameters.AddWithValue($"@k{index}", ParseParameter(keyValues[index], keyFields[index].FieldType));
        }

        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) > 0;
    }

    private static string NormalizeTable(string tableName)
    {
        tableName = (tableName ?? string.Empty).Trim();
        if (AllowedTables.Contains(tableName))
        {
            return tableName;
        }

        var decoded = ParameterReference.Decode(tableName);
        if (AllowedTables.Contains(decoded))
        {
            return decoded;
        }

        throw new InvalidOperationException("Table is not registered as a parameter.");
    }

    private static List<ParameterFieldDto> GetKeyFields(List<ParameterFieldDto> fields)
    {
        var keys = fields.Where(e => e.IsKey).ToList();
        return keys.Count > 0 ? keys : new List<ParameterFieldDto> { fields[0] };
    }

    private static string Quote(string identifier)
        => "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private static object ParseParameter(string? value, string? type)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DBNull.Value;
        }

        return type?.ToLowerInvariant() switch
        {
            "bit" => value == "1" || bool.TryParse(value, out var bit) && bit,
            "number" or "int" or "decimal" => decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var number)
                ? number
                : DBNull.Value,
            "date" or "datetime" => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : DBNull.Value,
            _ => value,
        };
    }

    private static string? FormatValue(object value, string? type) => value switch
    {
        bool boolean => boolean ? "true" : "false",
        DateTime dateTime when string.Equals(type, "date", StringComparison.OrdinalIgnoreCase) => dateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    private static string MapSqlType(string type) => type.ToLowerInvariant() switch
    {
        "bit" => "bit",
        "int" or "bigint" or "smallint" or "tinyint" or "decimal" or "numeric" or "money" or "float" or "real" => "number",
        "date" or "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset" or "time" => "date",
        _ => "text",
    };

    private static string EncodeKey(IEnumerable<string?> values)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\u001f", values.Select(e => e ?? string.Empty))));

    private static List<string> DecodeKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return new List<string>();
        }

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(key)).Split('\u001f').ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static string? Get(Dictionary<string, string?> values, string key)
        => values.TryGetValue(key, out var value) ? value : null;

    private static string SelfAuditSuffix(bool selfAction)
        => selfAction ? " Self-approved/rejected by superadmin." : string.Empty;

    private static bool IsAuditDetail(string column) => column is
        "approval_type_id" or "approved_by" or "approved_date"
        or "created_by" or "created_date" or "modified_by" or "modified_date"
        or "deleted_by" or "deleted_date" or "status_approval";

    private static bool IsSensitiveParameterColumn(string column)
        => column.Equals("configuration_json", StringComparison.OrdinalIgnoreCase)
           || column.Contains("password", StringComparison.OrdinalIgnoreCase)
           || column.Contains("secret", StringComparison.OrdinalIgnoreCase)
           || column.Contains("refresh_token", StringComparison.OrdinalIgnoreCase);

    private static string TypeLabel(string? type) => type switch
    {
        Const.ApprovalType.ADD => "Add",
        Const.ApprovalType.MODIFIED => "Modify",
        Const.ApprovalType.DELETE => "Delete",
        _ => type ?? string.Empty,
    };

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
