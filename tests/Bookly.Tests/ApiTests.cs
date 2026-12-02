using System.Net;
using System.Net.Http.Json;
using Bookly.Web.Api;

namespace Bookly.Tests;

public class ApiTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly DateTimeOffset MondayTen = TestApp.CairoTime(12, 7, 10);

    [Fact]
    public async Task Customer_can_book_look_up_and_cancel()
    {
        var s = await app.SeedAsync();
        var http = app.CreateClient();
        var root = $"/api/v1/businesses/{s.Business.Slug}";

        var services = (await http.GetFromJsonAsync<List<ServiceDto>>($"{root}/services"))!;
        Assert.Equal(["Check-up"], services.Select(x => x.Name));
        Assert.Equal(2, services[0].Staff.Count);

        var times = await http.GetFromJsonAsync<List<TimeDto>>($"{root}/availability?serviceId={s.Service.Id}&date=2026-12-07&staffId={s.Sara.Id}");
        Assert.Contains(times!, t => t.Local == "2026-12-07T10:00");

        var body = new CreateBookingDto(s.Service.Id, s.Sara.Id, MondayTen, "Mona Saeed", "mona@example.com", null, null);
        var created = await http.PostAsJsonAsync($"{root}/bookings", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var booking = await created.Content.ReadFromJsonAsync<BookingDto>();
        Assert.NotNull(booking!.ManageToken);

        var again = await http.PostAsJsonAsync($"{root}/bookings", body with { Email = "other@example.com" });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        var lookedUp = await http.GetFromJsonAsync<BookingDto>($"/api/v1/bookings/{booking.ManageToken}");
        Assert.Equal("Confirmed", lookedUp!.Status);
        Assert.Equal("Sara Nabil", lookedUp.Staff);

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/v1/bookings/{booking.ManageToken}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.DeleteAsync($"/api/v1/bookings/{booking.ManageToken}")).StatusCode);

        times = await http.GetFromJsonAsync<List<TimeDto>>($"{root}/availability?serviceId={s.Service.Id}&date=2026-12-07&staffId={s.Sara.Id}");
        Assert.Contains(times!, t => t.Local == "2026-12-07T10:00");
    }

    [Fact]
    public async Task Tampered_or_made_up_tokens_find_nothing()
    {
        var s = await app.SeedAsync();
        var http = app.CreateClient();
        var created = await http.PostAsJsonAsync($"/api/v1/businesses/{s.Business.Slug}/bookings",
            new CreateBookingDto(s.Service.Id, null, MondayTen, "Mona Saeed", "mona@example.com", null, null));
        var token = (await created.Content.ReadFromJsonAsync<BookingDto>())!.ManageToken!;

        var tampered = (token[0] == 'A' ? 'B' : 'A') + token[1..];

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/v1/bookings/{tampered}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/v1/bookings/hello")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.DeleteAsync($"/api/v1/bookings/{tampered}")).StatusCode);
    }

    [Fact]
    public async Task Bad_input_gets_a_validation_problem()
    {
        var s = await app.SeedAsync();
        var http = app.CreateClient();

        var response = await http.PostAsJsonAsync($"/api/v1/businesses/{s.Business.Slug}/bookings",
            new CreateBookingDto(s.Service.Id, null, MondayTen, "Mona", "not-an-email", null, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Unknown_business_is_404()
    {
        var http = app.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/v1/businesses/nobody-here")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/v1/businesses/nobody-here/services")).StatusCode);
    }

    [Fact]
    public async Task A_booking_that_already_started_cannot_be_cancelled_by_link()
    {
        using var own = new TestApp();
        var s = await own.SeedAsync();
        var http = own.CreateClient();
        var created = await http.PostAsJsonAsync($"/api/v1/businesses/{s.Business.Slug}/bookings",
            new CreateBookingDto(s.Service.Id, null, MondayTen, "Mona Saeed", "mona@example.com", null, null));
        var token = (await created.Content.ReadFromJsonAsync<BookingDto>())!.ManageToken!;

        own.Clock.SetUtcNow(MondayTen.AddMinutes(5));

        Assert.Equal(HttpStatusCode.Conflict, (await http.DeleteAsync($"/api/v1/bookings/{token}")).StatusCode);
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var http = app.CreateClient();
        Assert.Equal("Healthy", await http.GetStringAsync("/health"));
    }
}
