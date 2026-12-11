using System.Text.Json.Serialization;

namespace MockErp.Api.Services;

[JsonConverter(typeof(JsonStringEnumConverter<FailureMode>))]
public enum FailureMode
{
    Off,
    Unavailable,
    Error500,
    Timeout,
    Slow
}

public sealed class FailModeState
{
    private volatile FailureMode _mode;

    public FailureMode Mode
    {
        get => _mode;
        set => _mode = value;
    }
}

public sealed class FailModeMiddleware(RequestDelegate next, FailModeState state, IConfiguration configuration)
{
    private readonly TimeSpan _timeoutDelay = configuration.GetValue("Erp:TimeoutModeDelay", TimeSpan.FromSeconds(15));
    private readonly TimeSpan _slowDelay = configuration.GetValue("Erp:SlowModeDelay", TimeSpan.FromSeconds(2));

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
        {
            await next(context);
            return;
        }

        switch (state.Mode)
        {
            case FailureMode.Unavailable:
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            case FailureMode.Error500:
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await context.Response.WriteAsync("Simulated ERP failure.");
                return;
            case FailureMode.Slow:
                await Task.Delay(_slowDelay, context.RequestAborted);
                await next(context);
                return;
            case FailureMode.Timeout:
                await RespondLateAsync(context);
                return;
            default:
                await next(context);
                return;
        }
    }

    private async Task RespondLateAsync(HttpContext context)
    {
        var original = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context);
        }
        finally
        {
            context.Response.Body = original;
        }

        await Task.Delay(_timeoutDelay, CancellationToken.None);
        if (context.RequestAborted.IsCancellationRequested)
        {
            return;
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(original, context.RequestAborted);
    }
}
