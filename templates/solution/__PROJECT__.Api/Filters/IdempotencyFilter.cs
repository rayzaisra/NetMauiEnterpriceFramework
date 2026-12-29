using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

using __PROJECT__.Api.Helpers;
using __PROJECT__.Application.Common;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Api.Filters;

public sealed class IdempotencyFilter : IAsyncResourceFilter
{
    private const string HeaderName = "Idempotency-Key";
    private const int MaxStoredResponseBytes = 64 * 1024;
    private const int WaitAttempts = 20;
    private const int WaitDelayMs = 100;
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<IdempotencyFilter> _logger;

    public IdempotencyFilter(IUnitOfWork unitOfWork, ILogger<IdempotencyFilter> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        var method = request.Method.ToUpperInvariant();
        if (method is not ("POST" or "PUT" or "PATCH" or "DELETE"))
        {
            await next();
            return;
        }

        var rawKey = request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            await next();
            return;
        }

        if (!IdempotencyFingerprint.TryNormalizeKey(rawKey, out var key, out var keyError)
            || string.IsNullOrWhiteSpace(key))
        {
            context.Result = ErrorResult(
                StatusCodes.Status400BadRequest,
                keyError ?? "Idempotency-Key is invalid.");
            return;
        }

        var cancellationToken = context.HttpContext.RequestAborted;
        var userId = ResolveUserId(context.HttpContext);
        var path = NormalizePath(request.Path);
        request.EnableBuffering();
        if (request.Body.CanSeek)
        {
            request.Body.Position = 0;
        }

        var requestHash = await IdempotencyFingerprint.ComputeRequestHashAsync(
            method,
            path,
            request.QueryString.Value,
            request.Body,
            cancellationToken);
        if (request.Body.CanSeek)
        {
            request.Body.Position = 0;
        }

        var now = DateTime.Now;
        Guid? reservationId = null;
        for (var round = 0; round < 2 && reservationId == null; round++)
        {
            tb_idempotency_key? existing = null;
            for (var attempt = 0; attempt < 2 && reservationId == null; attempt++)
            {
                existing = await _unitOfWork.IdempotencyKeys.GetAsync(
                    userId,
                    method,
                    path,
                    key,
                    cancellationToken);
                if (existing != null && existing.expires_date != null && existing.expires_date <= now)
                {
                    await _unitOfWork.IdempotencyKeys.DeleteAsync(existing.id, cancellationToken);
                    existing = null;
                }

                if (existing != null)
                {
                    break;
                }

                var row = new tb_idempotency_key
                {
                    id = Guid.NewGuid(),
                    user_id = userId,
                    method = method,
                    path = path,
                    key = key,
                    request_hash = requestHash,
                    status_code = 0,
                    response_body = null,
                    created_date = now,
                    expires_date = now.Add(Ttl),
                };
                if (await _unitOfWork.IdempotencyKeys.TryInsertAsync(row, cancellationToken))
                {
                    reservationId = row.id;
                    break;
                }
            }

            if (reservationId != null)
            {
                break;
            }

            if (existing == null)
            {
                existing = await _unitOfWork.IdempotencyKeys.GetAsync(
                    userId,
                    method,
                    path,
                    key,
                    cancellationToken);
            }

            if (existing == null)
            {
                context.Result = ErrorResult(
                    StatusCodes.Status409Conflict,
                    "A request with this Idempotency-Key is still being processed.");
                return;
            }

            if (!string.Equals(existing.request_hash, requestHash, StringComparison.Ordinal))
            {
                context.Result = ErrorResult(
                    StatusCodes.Status409Conflict,
                    "Idempotency-Key was already used with a different request.");
                return;
            }

            if (existing.response_body != null)
            {
                context.Result = ReplayResult(existing);
                return;
            }

            var reservationDisappeared = false;
            for (var attempt = 0; attempt < WaitAttempts; attempt++)
            {
                await Task.Delay(WaitDelayMs, cancellationToken);
                var updated = await _unitOfWork.IdempotencyKeys.GetAsync(
                    userId,
                    method,
                    path,
                    key,
                    cancellationToken);
                if (updated == null)
                {
                    reservationDisappeared = true;
                    break;
                }

                if (!string.Equals(updated.request_hash, requestHash, StringComparison.Ordinal))
                {
                    context.Result = ErrorResult(
                        StatusCodes.Status409Conflict,
                        "Idempotency-Key was already used with a different request.");
                    return;
                }

                if (updated.response_body != null)
                {
                    context.Result = ReplayResult(updated);
                    return;
                }
            }

            if (reservationDisappeared)
            {
                continue;
            }

            context.Result = ErrorResult(
                StatusCodes.Status409Conflict,
                "A request with this Idempotency-Key is still being processed.");
            return;
        }

        if (reservationId == null)
        {
            context.Result = ErrorResult(
                StatusCodes.Status409Conflict,
                "A request with this Idempotency-Key is still being processed.");
            return;
        }

        var response = context.HttpContext.Response;
        var originalBody = response.Body;
        await using var buffer = new MemoryStream();
        response.Body = buffer;

        try
        {
            await next();
        }
        catch
        {
            response.Body = originalBody;
            await TryDeleteReservationAsync(reservationId.Value);
            throw;
        }

        byte[] responseBytes;
        int statusCode;
        string contentType;
        try
        {
            responseBytes = buffer.ToArray();
            statusCode = response.StatusCode;
            contentType = response.ContentType ?? string.Empty;
        }
        finally
        {
            response.Body = originalBody;
        }

        var cacheable = statusCode < 500
                        && contentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase)
                        && responseBytes.Length <= MaxStoredResponseBytes;
        if (cacheable)
        {
            try
            {
                var bodyText = Encoding.UTF8.GetString(responseBytes);
                var updated = await _unitOfWork.IdempotencyKeys.TryUpdateResponseAsync(
                    reservationId.Value,
                    statusCode,
                    bodyText,
                    CancellationToken.None);
                if (!updated)
                {
                    _logger.LogWarning("Idempotency response could not be stored for key {Key}.", key);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Idempotency response store failed for key {Key}.", key);
            }
        }
        else
        {
            if (responseBytes.Length > MaxStoredResponseBytes)
            {
                _logger.LogWarning(
                    "Idempotency response exceeded {MaxBytes} bytes for key {Key}; reservation released.",
                    MaxStoredResponseBytes,
                    key);
            }

            await TryDeleteReservationAsync(reservationId.Value);
        }

        if (responseBytes.Length > 0)
        {
            await originalBody.WriteAsync(responseBytes, context.HttpContext.RequestAborted);
        }
    }

    private async Task TryDeleteReservationAsync(Guid id)
    {
        try
        {
            await _unitOfWork.IdempotencyKeys.DeleteAsync(id, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Idempotency reservation {Id} could not be released.", id);
        }
    }

    private static string ResolveUserId(HttpContext context)
    {
        if (context.User?.Identity?.IsAuthenticated == true)
        {
            var claim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrWhiteSpace(claim))
            {
                return claim.Length <= 100 ? claim : claim[..100];
            }
        }

        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var agent = context.Request.Headers.UserAgent.ToString();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{ip}|{agent}"));
        return "anon:" + Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }

    private static string NormalizePath(PathString path)
    {
        var value = path.Value ?? "/";
        if (value.Length > 1)
        {
            value = value.TrimEnd('/');
        }

        if (string.IsNullOrEmpty(value))
        {
            value = "/";
        }

        value = value.ToLowerInvariant();
        return value.Length > 400 ? value[..400] : value;
    }

    private static ContentResult ReplayResult(tb_idempotency_key row)
        => new()
        {
            StatusCode = row.status_code > 0 ? row.status_code : StatusCodes.Status200OK,
            Content = row.response_body ?? string.Empty,
            ContentType = "application/json; charset=utf-8",
        };

    private static ContentResult ErrorResult(int statusCode, string message)
        => new()
        {
            StatusCode = statusCode,
            Content = JsonSerializer.Serialize(ApiResponseFactory.Error<string>(message), JsonOptions),
            ContentType = "application/json; charset=utf-8",
        };
}
