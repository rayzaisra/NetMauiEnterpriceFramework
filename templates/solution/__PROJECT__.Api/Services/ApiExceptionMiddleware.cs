using System.Text.Json;

using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.EntityFrameworkCore;

using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Exceptions;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Api.Services;

public class ApiExceptionMiddleware
{
    internal const string RequestTimeoutTokenItemKey = "__RequestTimeoutToken";

    private readonly RequestDelegate _next;
    private readonly ILogger<ApiExceptionMiddleware> _logger;

    public ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IErrorLogService errorLog)
    {
        try
        {
            await _next(context);
        }
        catch (BadHttpRequestException ex)
        {
            await errorLog.LogAsync("Api", "ERROR", ex);
            _logger.LogWarning(
                ex,
                "Bad API request on {Method} {Path} (status {StatusCode})",
                context.Request.Method,
                context.Request.Path,
                ex.StatusCode);

            if (context.Response.HasStarted)
            {
                throw;
            }

            var statusCode = ex.StatusCode is StatusCodes.Status413PayloadTooLarge
                ? StatusCodes.Status413PayloadTooLarge
                : StatusCodes.Status400BadRequest;
            var message = statusCode == StatusCodes.Status413PayloadTooLarge
                ? "Request payload is too large."
                : "Invalid request.";
            await WriteErrorAsync(context, statusCode, message, message);
        }
        catch (ConcurrencyConflictException ex)
        {
            await errorLog.LogAsync("Api", "ERROR", ex);
            _logger.LogWarning(ex, "API concurrency conflict on {Method} {Path}", context.Request.Method, context.Request.Path);

            if (context.Response.HasStarted)
            {
                throw;
            }

            await WriteErrorAsync(
                context,
                StatusCodes.Status409Conflict,
                ConcurrencyConflictException.DefaultMessage,
                "Concurrency conflict.");
        }
        catch (DbUpdateConcurrencyException ex)
        {
            await errorLog.LogAsync("Api", "ERROR", ex);
            _logger.LogWarning(ex, "API concurrency conflict on {Method} {Path}", context.Request.Method, context.Request.Path);

            if (context.Response.HasStarted)
            {
                throw;
            }

            await WriteErrorAsync(
                context,
                StatusCodes.Status409Conflict,
                ConcurrencyConflictException.DefaultMessage,
                "Concurrency conflict.");
        }
        catch (OperationCanceledException ex)
        {
            await errorLog.LogAsync("Api", "ERROR", ex);
            _logger.LogWarning(ex, "API request canceled or timed out on {Method} {Path}", context.Request.Method, context.Request.Path);

            if (context.Response.HasStarted)
            {
                return;
            }

            await WriteErrorAsync(
                context,
                StatusCodes.Status504GatewayTimeout,
                "The request timed out.",
                "Request timed out.");
        }
        catch (Exception ex) when (IsRequestTimedOut(context))
        {
            await errorLog.LogAsync("Api", "ERROR", ex);
            _logger.LogWarning(ex, "API request timed out on {Method} {Path}", context.Request.Method, context.Request.Path);

            if (context.Response.HasStarted)
            {
                return;
            }

            await WriteErrorAsync(
                context,
                StatusCodes.Status504GatewayTimeout,
                "The request timed out.",
                "Request timed out.");
        }
        catch (Exception ex)
        {
            await errorLog.LogAsync("Api", "ERROR", ex);
            _logger.LogError(ex, "Unhandled API error on {Method} {Path}", context.Request.Method, context.Request.Path);

            if (context.Response.HasStarted)
            {
                throw;
            }

            await WriteErrorAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "Terjadi kesalahan pada server. Silakan hubungi administrator.",
                "Internal server error.");
        }
    }

    private static bool IsRequestTimedOut(HttpContext context)
    {
        if (context.Features.Get<IHttpRequestTimeoutFeature>()?.RequestTimeoutToken.IsCancellationRequested == true)
        {
            return true;
        }

        return context.Items.TryGetValue(RequestTimeoutTokenItemKey, out var value)
               && value is CancellationToken token
               && token.IsCancellationRequested;
    }

    private static async Task WriteErrorAsync(
        HttpContext context,
        int statusCode,
        string message,
        string error)
    {
        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";

        var response = new ApiResponse<string>
        {
            Success = false,
            Message = message,
            Code = Const.ERROR_CODE,
            Errors = new List<ApiError>
            {
                new() { Field = string.Empty, Message = error },
            },
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(
            response,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }
}
