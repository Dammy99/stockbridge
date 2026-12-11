using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace StockBridge.Api.Auth;

public sealed class DashboardOptions
{
    public const string SectionName = "Dashboard";

    public string AdminUser { get; set; } = "admin";
    public string? AdminPassword { get; set; }
    public string? ApiKey { get; set; }
    public bool DemoMode { get; set; }
}

public static class DashboardAuth
{
    public const string ApiKeyScheme = "ApiKey";
    public const string ApiPolicy = "api";

    public static IServiceCollection AddDashboardAuth(this IServiceCollection services)
    {
        services.AddOptions<DashboardOptions>().BindConfiguration(DashboardOptions.SectionName);

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.LoginPath = "/login";
                options.Cookie.Name = "stockbridge.auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.SlidingExpiration = true;
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.Events.OnRedirectToLogin = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api"))
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    }

                    context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                };
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyHandler>(ApiKeyScheme, null);

        services.AddAuthorizationBuilder()
            .AddPolicy(ApiPolicy, policy => policy
                .AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme, ApiKeyScheme)
                .RequireAuthenticatedUser());

        services.AddCascadingAuthenticationState();
        return services;
    }

    public static IEndpointRouteBuilder MapDashboardAuth(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/auth").WithTags("Auth").ExcludeFromDescription();

        group.MapPost("/login", async (
            HttpContext context,
            [FromForm] string username,
            [FromForm] string password,
            [FromForm] string? returnUrl,
            IOptions<DashboardOptions> options) =>
        {
            var settings = options.Value;
            if (string.IsNullOrEmpty(settings.AdminPassword)
                || !Matches(username, settings.AdminUser)
                || !Matches(password, settings.AdminPassword))
            {
                return Results.LocalRedirect("/login?error=1");
            }

            await SignInAsync(context, settings.AdminUser);
            return Results.LocalRedirect(SafeReturnUrl(returnUrl));
        });

        group.MapPost("/demo", async (HttpContext context, [FromForm] string? returnUrl, IOptions<DashboardOptions> options) =>
        {
            if (!options.Value.DemoMode)
            {
                return Results.NotFound();
            }

            await SignInAsync(context, "demo");
            return Results.LocalRedirect(SafeReturnUrl(returnUrl));
        });

        group.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.LocalRedirect("/login");
        });

        return app;
    }

    private static Task SignInAsync(HttpContext context, string user)
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, user)], CookieAuthenticationDefaults.AuthenticationScheme);
        return context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
    }

    private static string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal)
            ? returnUrl
            : "/";

    internal static bool Matches(string? provided, string expected) =>
        provided is not null
        && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(provided)),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}

public sealed class ApiKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<DashboardOptions> dashboard)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string HeaderName = "X-Api-Key";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var expected = dashboard.Value.ApiKey;
        if (string.IsNullOrEmpty(expected) || !Request.Headers.TryGetValue(HeaderName, out var provided))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!DashboardAuth.Matches(provided.ToString(), expected))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid API key."));
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "api-client")], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
