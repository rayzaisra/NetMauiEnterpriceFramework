namespace __PROJECT__.Application.Interfaces;

public interface ISecurityAlertService
{
    Task EvaluateAsync(CancellationToken cancellationToken = default);
}
