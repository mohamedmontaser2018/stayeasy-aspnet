# StayEasy

A small hotel booking system built to explore one specific problem properly: **how do you stop two guests from double-booking the same room when SQL Server has no native way to express "these two date ranges must not overlap"?** ASP.NET Core 10 Web API + SQL Server, with a minimal vanilla-JS SPA frontend.

## The interesting part: preventing overlapping bookings without a native exclusion constraint

PostgreSQL has `EXCLUDE USING gist (room_id WITH =, daterange(check_in, check_out) WITH &&)` — a single constraint that makes overlapping ranges physically impossible to insert. SQL Server has nothing equivalent. Without one, "check for an overlap, then insert if there isn't one" is exactly the kind of check-then-act sequence that races: two concurrent requests can both run the overlap check, both see zero conflicting rows, and both insert — a silent double-booking.

`BookingService.CreateBookingAsync` (`src/StayEasy.Infrastructure/Services/BookingService.cs`) closes that gap with an explicit transaction plus SQL Server locking hints, rather than relying on EF Core's LINQ:

```csharp
await using var transaction = await _db.Database.BeginTransactionAsync(ct);

var overlapping = await _db.Bookings
    .FromSqlInterpolated($@"
        SELECT * FROM Bookings WITH (UPDLOCK, HOLDLOCK)
        WHERE RoomId = {roomId}
          AND Status = {confirmedStatus}
          AND CheckIn < {checkOut}
          AND CheckOut > {checkIn}")
    .AsNoTracking()
    .ToListAsync(ct);

if (overlapping.Count > 0)
{
    await transaction.RollbackAsync(ct);
    throw new BookingConflictException(roomId, checkIn, checkOut);
}

_db.Bookings.Add(new Booking { RoomId = roomId, GuestId = guestId, CheckIn = checkIn, CheckOut = checkOut });
await _db.SaveChangesAsync(ct);
await transaction.CommitAsync(ct);
```

What the two table hints are actually doing:

- **`UPDLOCK`** takes an update-intent lock on whatever rows/range the `SELECT` touches. If a second transaction runs the *same* query concurrently, it doesn't just read stale data past a locked row — it physically blocks on the `SELECT` itself until the first transaction commits or rolls back. That's what closes the check-then-act race: the two overlap checks can no longer both run "in parallel" and both see zero conflicts.
- **`HOLDLOCK`** is SQL Server's per-query equivalent of `SERIALIZABLE` isolation, scoped to just this one statement rather than the whole transaction. Held-until-commit, and — critically — if there's a supporting index, it takes a **key-range lock**, not just row locks. That matters because when there's *no* existing booking yet, a plain row lock would lock nothing at all, and a second transaction's `INSERT` into that empty "gap" wouldn't be blocked by anything (the classic *phantom read* problem). A key-range lock blocks writes into the gap itself, not just already-visible rows.
- The range lock needs a supporting index to be scoped tightly instead of escalating to a full table lock. `StayEasyDbContext` defines `IX_Bookings_RoomId_CheckIn_CheckOut` with `RoomId` as the leading column specifically for this — it means the range lock is scoped to *that one room*, so two guests booking two *different* rooms at the same instant are never serialized against each other. Only concurrent attempts on the *same* room contend.

Net effect: of two concurrent, overlapping `CreateBookingAsync` calls for the same room, the second blocks on its `SELECT` until the first's transaction commits, then re-runs the (now unblocked) query, sees the just-committed row, and is correctly rejected with `BookingConflictException` (mapped to HTTP 409 in `BookingsController`). Exactly one of the two ever succeeds — never zero, never both.

### Why not just wrap the whole transaction in `SERIALIZABLE`?

That was the other option the brief allowed, and it would also be correct. `UPDLOCK, HOLDLOCK` was chosen instead because it scopes the serializable-level guarantee to the *one query* that actually needs it (the overlap check), rather than every read the transaction happens to make. A full `SERIALIZABLE` transaction isolation level would apply the same range-locking behavior to any other query run inside the same transaction too, which is broader than this code needs and easier to accidentally weaken (e.g. by re-reading the room without the hint after touching it once with the lock already in place). `UPDLOCK, HOLDLOCK` on the specific overlap-check statement is the pattern Microsoft's own docs recommend for exactly this "insert-if-not-exists" shape.

### How the concurrency claim is actually tested

`tests/StayEasy.Tests/BookingServiceTests.cs` runs against a real SQL Server database — `StayEasyTestDb` on the same local instance as the app's `StayEasyDb`, never an in-memory EF provider — because the entire point is proving the lock hints behave correctly against real SQL Server lock/transaction machinery, not against a fake that doesn't have that machinery at all.

`CreateBooking_TwoConcurrentOverlappingRequestsSameRoom_OnlyOneSucceeds` creates **two separate `StayEasyDbContext` instances** (each with its own `SqlConnection`, exactly like two separate concurrent API requests would each get their own scoped `DbContext`), then fires both `CreateBookingAsync` calls together via `Task.WhenAll` for overlapping date ranges on the same room. It asserts exactly one call succeeds, the other throws `BookingConflictException`, and the room ends up with exactly one confirmed booking afterward — not two, not zero.

**What this does not cover, and what a full load test would need to add:** this is an in-process test — two `Task`s inside one xUnit test process, each opening its own DB connection, but still one CLR process and one connection pool. It proves the row/range locking is correct under real concurrent SQL Server transactions. It does **not** prove behavior at scale: many concurrent requests across multiple app instances hitting a shared connection pool, lock-wait queueing time under real load, or the app's chosen `CommandTimeout` being long enough that a legitimately-blocked request doesn't get killed before its turn comes up. A proper load test (e.g. k6 or a small custom harness firing dozens of real concurrent HTTP requests at a running `dotnet run` instance) would be the next step to validate throughput and tune the lock-wait timeout, not just correctness.

## Rest of the app

- **Auth:** a lightweight custom `User` table + JWT (not full ASP.NET Core Identity — deliberately simpler for this scope). Passwords hashed with PBKDF2 (`Rfc2898DeriveBytes`, 100k iterations, `System.Security.Cryptography`), tokens signed HMAC-SHA256 via `System.IdentityModel.Tokens.Jwt`.
- **Domain:** `Room` (number, type, nightly rate), `Booking` (room, guest, check-in/out, status), `User`.
- **API surface:**

| Method | Path | Auth | Notes |
|---|---|---|---|
| POST | `/api/auth/register` | – | returns JWT |
| POST | `/api/auth/login` | – | returns JWT |
| GET | `/api/rooms` | – | all rooms |
| GET | `/api/rooms/available?checkIn=&checkOut=` | – | rooms with no overlapping confirmed booking |
| GET | `/api/rooms/{id}/availability?checkIn=&checkOut=` | – | single-room boolean check |
| POST | `/api/bookings` | token | 200 success / 409 conflict / 404 room / 400 invalid range |
| GET | `/api/bookings/mine` | token | current user's bookings |
| POST | `/api/bookings/{id}/cancel` | token | 204 / 404 / 403 (not your booking) |

- **Frontend:** a single-page vanilla HTML/CSS/JS app served as static files from `src/StayEasy.Api/wwwroot` (`index.html` / `app.js` / `style.css`) — no build step, no framework, calling the same-origin REST API with a JWT kept in `localStorage`. Chosen over Razor Pages / React specifically to verify fast and cleanly, since the backend and its concurrency story are the point of this project.

## Stack

- **Backend:** ASP.NET Core 10 Web API (C#), split into `StayEasy.Core` (entities, exceptions, interfaces — no dependencies), `StayEasy.Infrastructure` (EF Core `DbContext`, `BookingService`, JWT/password hashing), `StayEasy.Api` (controllers, DI wiring, static frontend).
- **Database:** SQL Server (native Windows service on the dev machine, Windows Integrated/Trusted auth — no SQL login needed), accessed through `Microsoft.Data.SqlClient` via EF Core 10's SQL Server provider. Two databases only: `StayEasyDb` (app) and `StayEasyTestDb` (tests) — nothing else on the shared instance is touched.
- **Tests:** xUnit, run against real `StayEasyTestDb`.

## Running it locally

```bash
# from the repo root
dotnet restore
dotnet build

# apply migrations to create StayEasyDb (uses appsettings.Development.json)
dotnet tool install --global dotnet-ef   # if not already installed
$env:ASPNETCORE_ENVIRONMENT="Development"
dotnet ef database update --project src/StayEasy.Infrastructure --startup-project src/StayEasy.Api

# run the real test suite against StayEasyTestDb (created automatically on first run)
dotnet test

# run the API + frontend
dotnet run --project src/StayEasy.Api
# → http://localhost:5115  (frontend at /, API at /api/...)
```

`appsettings.Development.json` (gitignored) holds the local connection string and JWT signing key:

```json
{
  "ConnectionStrings": {
    "StayEasyDb": "Server=localhost;Database=StayEasyDb;Trusted_Connection=True;TrustServerCertificate=True;"
  },
  "Jwt": {
    "SigningKey": "replace-with-a-real-secret-in-any-non-local-environment",
    "Issuer": "StayEasy",
    "Audience": "StayEasyClient",
    "ExpiryMinutes": 120
  }
}
```

`StayEasyTestDb` is picked up automatically by the test fixture (`tests/StayEasy.Tests/Infrastructure/DatabaseFixture.cs`) using the same trusted-connection pattern, and is created + migrated the first time the test suite runs.

## Verified results (actual runs, not illustrative)

- `dotnet build` → **0 errors** (a handful of `NU1903` NuGet advisory warnings from transitive JWT/OpenAPI dependencies pulling an older `System.Security.Cryptography.Xml`; not a compile error, doesn't affect anything this app actually uses).
- `dotnet test` against real `StayEasyTestDb` → **9 passed, 0 failed**, covering: non-overlapping booking succeeds; overlapping booking on the same room rejected with the original booking left untouched; identical date range rejected; partially-overlapping date range rejected; back-to-back adjacent ranges (checkout == checkin) both succeed, proving the boundary predicate isn't over-restrictive; a different room with the same dates succeeds; cancel-then-rebook the same range succeeds; available-rooms search excludes a booked room; and the concurrency test above (two concurrent overlapping requests on the same room → exactly one success, one `BookingConflictException`, one confirmed row in the DB afterward).
- Manual smoke test against a running `dotnet run` instance: register two guests → login → list rooms → check availability → book room 1 for guest 1 (`200`) → book the *same* room with an overlapping range for guest 2 (`409 Conflict`, exact error: `"Room 1 is already booked for some part of 2027-11-03 to 2027-11-08."`) → book a *different* room with the *same* dates for guest 2 (`200`) → list each guest's own bookings (correctly scoped) → cancel a booking (`204`) → re-list and confirm status flips to `Cancelled`. Frontend static files (`/`, `/app.js`, `/style.css`) all served `200` from the same running instance.

## Notes on this environment

Built and run on a machine where SQL Server runs natively as a Windows service (not Docker), using Windows Integrated/Trusted authentication rather than a SQL login — hence no password in any connection string. NuGet's global packages folder is redirected to `D:\nuget-cache` via `NuGet.Config` at the repo root, since the machine's `C:` drive runs chronically low on free space.
