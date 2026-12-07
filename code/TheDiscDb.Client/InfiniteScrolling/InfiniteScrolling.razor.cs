using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace TheDiscDb.Components.InfiniteScrolling;

public partial class InfiniteScrolling<T> : ComponentBase, IAsyncDisposable
{
    [Inject]
    private IJSRuntime JSRuntime { get; set; } = null!;

    private List<T> _items = new();
    private ElementReference _lastItemIndicator;
    private DotNetObjectReference<InfiniteScrolling<T>>? _currentComponentReference;
    private IJSObjectReference? _module;
    private IJSObjectReference? _instance;
    private bool _loading;
    private bool _newItemsAdded;
    private CancellationTokenSource? _loadItemsCts;

    [Parameter]
    public InfiniteScrollingItemsProviderRequestDelegate<T>? ItemsProvider { get; set; }

    [Parameter]
    public RenderFragment<T>? ItemTemplate { get; set; }

    [Parameter]
    public RenderFragment? LoadingTemplate { get; set; }

    public async Task Refresh()
    {
        _items.Clear();
        await LoadMoreItems();
    }

    [JSInvokable]
    public async Task LoadMoreItems()
    {
        if (_loading || ItemsProvider == null)
            return;

        _loading = true;
        try
        {
            _loadItemsCts ??= new CancellationTokenSource();
            await InvokeAsync(StateHasChanged);
            try
            {
                var newItems = await ItemsProvider(new InfiniteScrollingItemsProviderRequest(_items.Count, _loadItemsCts.Token));
                _items.AddRange(newItems);
                _newItemsAdded = true;
            }
            catch (OperationCanceledException oce) when (_loadItemsCts == null || oce.CancellationToken == _loadItemsCts.Token)
            {
                // The pending load was cancelled.
            }
        }
        finally
        {
            _loading = false;
        }

        await InvokeAsync(StateHasChanged);
    }

    protected override async Task OnInitializedAsync()
    {
        await LoadMoreItems();
    }

    private bool _jsInitialized;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            if (!_jsInitialized)
            {
                if (string.IsNullOrEmpty(_lastItemIndicator.Id))
                    return;

                _module ??= await JSRuntime.InvokeAsync<IJSObjectReference>("import", "/infinite-scrolling.js");
                _currentComponentReference ??= DotNetObjectReference.Create(this);
                _instance = await _module.InvokeAsync<IJSObjectReference>("initialize", _lastItemIndicator, _currentComponentReference);
                _jsInitialized = true;
            }

            if (_newItemsAdded)
            {
                _newItemsAdded = false;
                if (_instance is not null)
                    await _instance.InvokeVoidAsync("onNewItems");
            }
        }
        catch (JSException ex)
        {
            await DispatchExceptionAsync(ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_loadItemsCts != null)
        {
            await _loadItemsCts.CancelAsync();
            _loadItemsCts.Dispose();
            _loadItemsCts = null;
        }

        if (_instance != null)
        {
            try
            {
                await _instance.InvokeVoidAsync("dispose");
                await _instance.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // The browser has already released the observer with the circuit.
            }
            finally
            {
                _instance = null;
            }
        }

        if (_module != null)
        {
            try
            {
                await _module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }

        _currentComponentReference?.Dispose();
    }
}
