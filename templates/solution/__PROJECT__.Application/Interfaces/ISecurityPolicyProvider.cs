using __PROJECT__.Application.DTOs.General;

namespace __PROJECT__.Application.Interfaces;

public interface ISecurityPolicyProvider
{
    Task<SecurityPolicySettings> GetAsync(CancellationToken cancellationToken = default);
}
