using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Api.Services;

public class BrowserIdentityContext : IBrowserIdentityContext
{
    public const string DefaultCookieName = "ryzcore_browser_id";
    public const string DefaultHeaderName = "X-Browser-Id";
    public const string IssuedHeaderName = "X-Browser-Id-Issued";

    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IBrowserIdentityService _browserIdentityService;
    private readonly string _cookieName;
    private readonly string _headerName;

    private bool _resolved;
    private string? _browserId;
    private string? _rawToken;
    private string? _issuedBrowserToken;
    private bool _tokenFromCookie;
    private bool _tokenFromHeader;

    public BrowserIdentityContext(
        IHttpContextAccessor httpContextAccessor,
        IBrowserIdentityService browserIdentityService,
        IConfiguration configuration)
    {
        _httpContextAccessor = httpContextAccessor;
        _browserIdentityService = browserIdentityService;
        _cookieName = configuration["BrowserBinding:CookieName"] ?? DefaultCookieName;
        _headerName = configuration["BrowserBinding:HeaderName"] ?? DefaultHeaderName;
    }

    public string? BrowserId
    {
        get
        {
            Resolve();
            return _browserId;
        }
    }

    public bool HasBrowserToken
    {
        get
        {
            Resolve();
            return !string.IsNullOrWhiteSpace(_rawToken);
        }
    }

    public string? IssuedBrowserToken
    {
        get
        {
            Resolve();
            return _issuedBrowserToken;
        }
    }

    public string CookieName => _cookieName;

    public string HeaderName => _headerName;

    public bool ShouldSetCookie
    {
        get
        {
            Resolve();
            return _issuedBrowserToken != null && (!_tokenFromHeader || _tokenFromCookie || !HasHeaderTransport());
        }
    }

    public bool ShouldSetHeader
    {
        get
        {
            Resolve();
            return _issuedBrowserToken != null && (_tokenFromHeader || HasHeaderTransport() || !_tokenFromCookie);
        }
    }

    public string EnsureBrowserId()
    {
        Resolve();
        if (!string.IsNullOrWhiteSpace(_browserId) && !string.IsNullOrWhiteSpace(_rawToken))
        {
            return _browserId;
        }

        var issued = _browserIdentityService.CreateSignedBrowserId();
        if (!_browserIdentityService.TryValidate(issued, out var browserId))
        {
            throw new InvalidOperationException("Failed to generate a browser identity token.");
        }

        _rawToken = issued;
        _browserId = browserId;
        _issuedBrowserToken = issued;
        return browserId;
    }

    private void Resolve()
    {
        if (_resolved)
        {
            return;
        }

        _resolved = true;
        var context = _httpContextAccessor.HttpContext;
        if (context == null)
        {
            return;
        }

        if (context.Request.Cookies.TryGetValue(_cookieName, out var cookieToken)
            && !string.IsNullOrWhiteSpace(cookieToken))
        {
            _tokenFromCookie = true;
            if (_browserIdentityService.TryValidate(cookieToken, out var cookieBrowserId))
            {
                _rawToken = cookieToken;
                _browserId = cookieBrowserId;
                return;
            }
        }

        if (context.Request.Headers.TryGetValue(_headerName, out var headerValues))
        {
            var headerToken = headerValues.ToString();
            if (!string.IsNullOrWhiteSpace(headerToken))
            {
                _tokenFromHeader = true;
                if (_browserIdentityService.TryValidate(headerToken, out var headerBrowserId))
                {
                    _rawToken = headerToken;
                    _browserId = headerBrowserId;
                    return;
                }
            }
        }

        // Invalid/missing token: keep null so EnsureBrowserId() issues a new one.
        _rawToken = null;
        _browserId = null;
    }

    private bool HasHeaderTransport()
    {
        var context = _httpContextAccessor.HttpContext;
        if (context == null)
        {
            return false;
        }

        return context.Request.Headers.ContainsKey(_headerName);
    }
}
