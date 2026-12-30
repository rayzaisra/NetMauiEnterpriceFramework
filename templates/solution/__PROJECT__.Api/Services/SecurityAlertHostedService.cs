using Microsoft.Extensions.Options;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Api.Services;

public class SecurityAlertHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SecurityAlertOptions _options;
    private readonly ILogger<SecurityAlertHostedService> _logger;

    public SecurityAlertHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<SecurityAlertOptions> options,
        ILogger<SecurityAlertHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Max(1, _options.IntervalMinutes));
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<ISecurityAlertService>();
                await service.EvaluateAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Security alert evaluation failed.");
            }
        }
    }
}
