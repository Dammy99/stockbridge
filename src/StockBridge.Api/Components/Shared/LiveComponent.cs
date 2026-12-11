using Microsoft.AspNetCore.Components;
using StockBridge.Api.Dashboard;

namespace StockBridge.Api.Components.Shared;

public abstract class LiveComponent : ComponentBase, IDisposable
{
    private static readonly TimeSpan FallbackRefresh = TimeSpan.FromSeconds(5);
    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;
    private bool _loading;

    [Inject]
    private LiveUpdates Updates { get; set; } = default!;

    protected bool Loaded { get; private set; }

    protected abstract Task LoadAsync(CancellationToken cancellationToken);

    protected override async Task OnInitializedAsync()
    {
        _cts = new CancellationTokenSource();
        await RefreshAsync();
        Updates.Changed += OnChanged;
    }

    protected override void OnAfterRender(bool firstRender)
    {
        if (firstRender && _timer is null && _cts is not null)
        {
            _timer = new PeriodicTimer(FallbackRefresh);
            _ = TickAsync(_timer, _cts.Token);
        }
    }

    protected async Task RefreshAsync()
    {
        if (_loading || _cts is null)
        {
            return;
        }

        _loading = true;
        try
        {
            await LoadAsync(_cts.Token);
            Loaded = true;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _loading = false;
        }
    }

    public void Dispose()
    {
        Updates.Changed -= OnChanged;
        _cts?.Cancel();
        _cts?.Dispose();
        _timer?.Dispose();
        GC.SuppressFinalize(this);
    }

    private void OnChanged() => _ = InvokeAsync(async () =>
    {
        await RefreshAsync();
        StateHasChanged();
    });

    private async Task TickAsync(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await InvokeAsync(async () =>
                {
                    await RefreshAsync();
                    StateHasChanged();
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
