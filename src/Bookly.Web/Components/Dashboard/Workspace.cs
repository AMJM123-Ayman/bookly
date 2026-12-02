using Bookly.Domain;
using Bookly.Infrastructure.Bookings;
using Bookly.Infrastructure.Data;
using Microsoft.AspNetCore.Components;

namespace Bookly.Web.Components.Dashboard;

public sealed record Toast(string Title, string? Text, bool Ok, Guid Id);

/// <summary>
/// What every dashboard page shares for one signed-in owner: their business, live booking changes and
/// toasts. Created by the dashboard layout and passed down as a cascading value.
/// </summary>
public sealed class Workspace(Business business, string ownerName)
{
    public Business Business { get; private set; } = business;
    public string OwnerName { get; } = ownerName;

    public event Action<BookingChanged>? BookingsChanged;
    public event Action? BusinessChanged;
    public event Action<Toast>? Toasted;

    public void RaiseBookingChanged(BookingChanged change) => BookingsChanged?.Invoke(change);

    public void Replace(Business business)
    {
        Business = business;
        BusinessChanged?.Invoke();
    }

    public void Toast(string title, string? text = null, bool ok = true) => Toasted?.Invoke(new(title, text, ok, Guid.NewGuid()));
}

/// <summary>Base for dashboard pages: a database pinned to the owner's business and a reload on live changes.</summary>
public abstract class DashboardPage : ComponentBase, IDisposable
{
    [CascadingParameter] public Workspace Workspace { get; set; } = default!;
    [Inject] protected TenantDb Dbs { get; set; } = default!;
    [Inject] protected BookingService Bookings { get; set; } = default!;

    protected Business Business => Workspace.Business;
    protected DateTimeOffset Now => Bookings.Now;
    protected DateOnly Today => Business.LocalDay(Now);

    protected Task<BooklyDb> OpenDbAsync() => Dbs.OpenAsync(Business.Id);

    protected override async Task OnInitializedAsync()
    {
        Workspace.BookingsChanged += OnBookingsChanged;
        await LoadAsync();
    }

    protected abstract Task LoadAsync();

    protected virtual void OnLiveChange(BookingChanged change) { }

    private void OnBookingsChanged(BookingChanged change) => _ = InvokeAsync(async () =>
    {
        OnLiveChange(change);
        await LoadAsync();
        StateHasChanged();
    });

    public virtual void Dispose()
    {
        Workspace.BookingsChanged -= OnBookingsChanged;
        GC.SuppressFinalize(this);
    }
}
