using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using System;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

namespace Lounge.Web.Authentication;

public class BasicAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly string _apiUsername;
    private readonly string _apiPassword;
    private readonly string _apiSecondaryPassword;

    public BasicAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IConfiguration configuration)
        : base(options, logger, encoder)
    {
        _apiUsername = configuration["APICredentials:Username"]!;
        _apiPassword = configuration["APICredentials:Password"]!;
        _apiSecondaryPassword = configuration["APICredentials:PasswordSecondary"]!;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out StringValues authorizationHeader) || !authorizationHeader.ToString().StartsWith("Basic "))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        try
        {
            var authenticationHeader = AuthenticationHeaderValue.Parse(authorizationHeader.ToString());
            var credentialBytes = Convert.FromBase64String(authenticationHeader.Parameter!);
            var credentials = Encoding.UTF8.GetString(credentialBytes).Split(':');
            var username = credentials[0];
            var password = credentials[1];

            var usernameMatch = string.Equals(username, this._apiUsername, StringComparison.Ordinal);
            var primaryPasswordMatch = !string.IsNullOrWhiteSpace(this._apiPassword) && string.Equals(password, this._apiPassword, StringComparison.Ordinal);
            var secondaryPasswordMatch = !string.IsNullOrWhiteSpace(this._apiSecondaryPassword) && string.Equals(password, this._apiSecondaryPassword, StringComparison.Ordinal);
            var passwordMatch = primaryPasswordMatch || secondaryPasswordMatch;

            if (usernameMatch && passwordMatch)
            {
                Claim[] claims = new[] { new Claim(ClaimTypes.NameIdentifier, username) };
                var identity = new ClaimsIdentity(claims, Scheme.Name);
                var principal = new ClaimsPrincipal(identity);
                var ticket = new AuthenticationTicket(principal, Scheme.Name);
                return Task.FromResult(AuthenticateResult.Success(ticket));
            }

            return Task.FromResult(AuthenticateResult.Fail("Invalid username or password"));
        }
        catch
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid Authorization header"));
        }
    }
}
