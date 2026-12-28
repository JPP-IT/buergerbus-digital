# Initiative and role contexts

## Global admin management

- `GET /api/v1/users` is global for `Admin`, including name/email search and the initiative column. An optional `initiativeId` can be used by future admin filters, but the roles page intentionally does not send it.
- `GET /api/v1/passengers` is global for `Admin`. The passenger page shows every initiative by default and provides an initiative filter in addition to its existing search. A new passenger gets the filtered initiative; without a filter the admin has to choose one.
- Admins may create, edit, move and deactivate passengers across initiatives through the existing management endpoints.

## Initiative-bound operation

- `GET /api/v1/drivers?initiativeId={id}` filters `Fahrer` through `Fahrer.Benutzer.InitiativeId` in the database.
- The dashboard requests drivers and known passengers with its active initiative ID. It clears these lists on a switch and closes any open ride dialog. Once the page of the initiatives shows that the active one is deleted, the admin's own becomes active again. If only the calendar notices, it takes the first one.
- Ride writes in `ValidateRideWriteAsync` already verify that the assigned driver and referenced regular passengers belong to the ride initiative. A driver from another initiative is rejected even if an API request is manipulated.
- `PUT /api/v1/drivers/{driverId}` finds the driver through the central filter. A driver of another initiative answers `404`, except for admins.
- `GET /api/v1/absences?initiativeId={id}` returns the absences of the drivers of one initiative. A new absence takes the initiative of the driver's account.
- `GET` and `PUT /api/v1/initiatives/{id}/settings` find the initiative through the central filter: another one answers `404`, except for admins.
- `GET` and `POST /api/v1/drivers/{driverId}/duty-times` find the driver through the central filter as well. The duty times carry the initiative of the driver's account and move with it.

## Authorization

The existing `Admin` role is the documented global management role. A `Disponent` is always constrained server-side to its signed `initiativeId`: user and passenger lists are filtered to that initiative, an explicit different `initiativeId` is rejected with HTTP 403, role changes on foreign users are forbidden, and `Admin` cannot be assigned by a disponent.

## Driver autocomplete

The driver autocomplete now closes immediately after click or Enter selection, updates the selected driver normally, closes on Escape or outside click, and opens again only after the user focuses or edits the search field. The result list uses `onMouseDown` and shares its containment ref with the actual driver search area, so an outside-click handler cannot close the list before `autofillFahrer` writes the persisted `fahrerId` and display name into the ride form.

## Verification

- `dotnet build backend/BuergerbusAPI.sln`
- `npm run build` in `frontend`
- `git diff --check`

## Central filter in the database context

The separation no longer depends on each endpoint. `AppDbContext` adds a named query filter (`AppDbContext.Initiatives.cs`) and `InitiativeScope` decides for every request whether it applies:

| Request | Visible data |
|---|---|
| `Admin`, background services, start-up | all initiatives |
| `Disponent`, `Fahrer`, `Gast` | only the initiative in the signed `initiativeId` claim |
| without login or without an initiative | nothing |

- Every table with an `InitiativeId` column gets the filter automatically. Tables without the column belong to the initiative of their user or ride. In the log of sent messages the column of `Notification` is only set for broadcasts of the disposition (F17), so only admins see all other messages. `NotificationRecipient` follows its message. `InitiativeFilterTests` fails as soon as a table has neither a filter nor an entry in the short list of shared tables.
- A record of another initiative therefore answers `404`, as if it did not exist.
- As a second safeguard `SaveChanges` refuses new, changed and deleted rows whose own `InitiativeId` names another initiative. It does not check tables without the column (roles of a user, drivers, participants, route segments, links, sessions, recipients of sent messages and the initiatives themselves) and not whether a vehicle, driver or passenger belongs to the same initiative as the ride. The endpoints have to check that, as `ValidateRideWriteAsync` does.
- `ExecuteUpdate` and `ExecuteDelete` skip `SaveChanges`, but respect the query filter.
- Login, refresh, logout and the links from mails are marked with `WorksAcrossInitiatives()`, because the initiative is not known there yet. A test lists these endpoints.
- Single queries use `AcrossInitiatives()` where they need more: login names are unique across all initiatives, rides show the name of the person who planned or last changed them, and their history who changed what, even if the account belongs to another initiative (an admin or a moved account), and deleting a passenger also clears former rides. Use it only if the response does not reveal data of other initiatives.
- Do not add an `Include` of `Fahrten.AngelegtVonUser`. The relation is required, so the filter would hide the whole ride if the creator belongs to another initiative.
- Moving an account to another initiative ends its open logins. Admins who move their own account stay logged in, and the frontend loads their profile again. An access token is only valid as long as its initiative is the current one; admins are exempt.
- A vehicle, a regular passenger or the account of a driver only moves to another initiative when it is no longer needed in a current or future ride of the former one. Otherwise the answer is `409` with the number of these rides. Drafts count too, a draft without an end until the end of its day. A completed ride counts until its planned end, because ticking off can be taken back. Past and cancelled rides do not count. A vehicle also stays as long as the former initiative has open rental requests for it, even if their period is over; here the answer is `409` with the number of these requests. Accepted and rejected ones do not count. Moving a vehicle takes its maintenance and damages along, moving an account the absences and duty times of its driver.
- Past rides of the former initiative keep the vehicle, the passenger and the driver. If the new initiative deletes one of them, these rides change as well. `ChangeRidesAsync` does this with `AppDbContext.AcrossInitiativesAsync`, which lifts the limit for this step only. Every ride gets its entry in the log under its own initiative.
- An initiative is only deleted once it has no accounts other than those of admins. Anybody else would end up in the default initiative and see its data. The preview names the number of accounts, and the button stays locked until they are moved or deleted. Accounts of admins move to the default initiative and have to log in again. If no initiative is named "Default", for example after renaming it, the preview says so and the button stays locked as well.
- Rides of other initiatives can still refer to vehicles and passengers of a deleted initiative that moved there earlier. These rides lose the vehicle and the link to the passenger, with an entry in their history. The name stays in the ride at first. From then on the passenger counts as one without an entry in the list, so the next cleanup removes the name from every ride whose retention period is already over, see [data-retention.md](data-retention.md).
