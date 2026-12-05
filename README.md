# Bookly

Online booking for small businesses: clinics, salons, studios. Each business gets a public booking page, a calendar for its staff, and email confirmations and reminders that go out on their own.

Built with .NET 11, ASP.NET Core and Blazor, end to end in C#.

**Live demo:** [bookly-ayman.runasp.net](https://bookly-ayman.runasp.net) (free hosting, so the first load can take a few seconds; demo data resets when the server restarts)

![Calendar, day view](docs/calendar.png)

## Why I built it

Booking systems are one of the most common requests I see from small businesses. They look simple until two customers click the same time slot, or the clocks change, or a dentist takes a week off. I wanted to build one where those cases are handled properly and covered by tests, not just the happy path.

## What it does

**For customers** (`/b/{business}`)
- Pick a service, a person (or "anyone available"), then a day from a month view that only lights up days with free times. No account needed.
- Get a confirmation email with a calendar invite, and a reminder the day before.
- Change or cancel from a private link in the email.

**For the business** (`/app`)
- Day and week calendar, one column per staff member with their photo and colour. Click a booking for details, drag it to move it. New bookings appear live.
- Bookings list with search and filters. Mark visits completed or no-show.
- Services (length, price, clean-up time), staff (who does what, weekly hours, breaks, time off).
- Settings: booking link, cover photo, brand colour, time zone, minimum notice, how far ahead people can book.

| Booking page | Overview |
|---|---|
| ![Public booking page](docs/booking-page.png) | ![Overview](docs/overview.png) |

| Week view | On a phone |
|---|---|
| ![Week view](docs/week.png) | <img src="docs/booking-phone.png" alt="Booking page on a phone" width="260" /> |

## The interesting parts

**No double booking.** Every staff member has a `ScheduleVersion` column used as an EF Core concurrency token. Saving a booking also bumps that version, so if two requests race for the same person, one save fails, re-checks the calendar and answers "slot taken". The tests run on SQLite; the PostgreSQL provider uses the same concurrency token but has no automated test yet. `Parallel_bookings_for_the_same_slot_only_one_wins` fires 8 requests at once and expects exactly one booking.

**Time zones.** Opening hours are wall-clock times in the business's zone (09:00 means 09:00 in Cairo, whatever the offset that day). Bookings are stored in UTC. On the day clocks go forward the missing hour isn't offered, and on the day they go back the repeated hour is offered once. Both cases have tests (`SlotTests`).

**One database, many businesses.** Services, staff, hours, time off and bookings all carry a `BusinessId`, and the `DbContext` filters on it in one place. The dashboard opens a context pinned to the signed-in owner's business, so a query can't reach another business's rows by accident. Tests try to.

**Emails that don't get lost.** Confirmation, new-time, cancellation and reminder emails are written to an outbox table in the same transaction as the booking change, then sent by a background worker with retries. In development they're saved as `.eml` files in `mail-outbox/`.

**Retries and more than one server.** `POST /bookings` takes an `Idempotency-Key` header, so a retried request returns the first booking instead of making a second. The reminder job and the email sender claim each row with a conditional update before touching it, so two app instances never send the same email.

**Customer links without a lookup table.** The "change or cancel" link is the booking id plus an HMAC of it. Nothing extra is stored, every email can carry a working link, and a copy of the database alone can't make one.

## Run it

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project src/Bookly.Web
```

Open http://localhost:5180. In development the database is created and filled with two demo businesses: **Nile Dental Clinic** and **Studio Noor**. "Open the demo" on the home page signs you in as the clinic owner.

With Docker:

```bash
docker build -t bookly .
docker run -p 8080:8080 -v bookly-data:/data \
  -e Links__Secret="at-least-32-characters-of-random-text" \
  -e Demo__Enabled=true \
  bookly
```

### Configuration

| Setting | Default | |
|---|---|---|
| `ConnectionStrings:Default` | `Data Source=bookly.db` | |
| `Database:Provider` | `Sqlite` | or `Postgres` |
| `Links:Secret` | (none) | required, signs customer links |
| `Email:Mode` | `Disabled` | `Pickup` writes .eml files, `Smtp` sends |
| `Email:Host`, `Port`, `Username`, `Password` | | SMTP details |
| `Email:PublicUrl` | `http://localhost:5180` | base for links in emails |
| `Demo:Enabled` | `false` (`true` in Development) | seed demo data |

## API

The booking page has a JSON API next to it, so a website widget or mobile app can do the same thing. OpenAPI document at `/openapi/v1.json`.

```
GET    /api/v1/businesses/{slug}
GET    /api/v1/businesses/{slug}/services
GET    /api/v1/businesses/{slug}/availability?serviceId=&date=2026-12-07&staffId=
POST   /api/v1/businesses/{slug}/bookings      201, or 409 if the slot was just taken (send Idempotency-Key to retry safely)
GET    /api/v1/bookings/{token}
DELETE /api/v1/bookings/{token}
```

```bash
curl -X POST http://localhost:5180/api/v1/businesses/nile-dental-clinic/bookings \
  -H "Content-Type: application/json" \
  -d '{"serviceId":"…","start":"2026-12-07T08:00:00Z","name":"Mona Saeed","email":"mona@example.com"}'
```

## Project layout

```
src/
  Bookly.Domain           entities and the slot finder (no EF, no ASP.NET)
  Bookly.Infrastructure   EF Core, booking service, outbox, reminder job
  Bookly.Web              Blazor pages, dashboard, sign-in, public API
tests/
  Bookly.Tests            slot finder, booking races, tenancy, API, emails
```

## Tests

```bash
dotnet test
```

49 tests. Integration tests run the real app against a throwaway SQLite file with a fake clock, so time-based rules (reminders, "can't cancel after it started") are tested without waiting.

## Not done yet

- Online payments (bookings are pay-at-the-venue for now)
- SMS / WhatsApp reminders
- Arabic interface
- Staff accounts with their own logins

## License

MIT
