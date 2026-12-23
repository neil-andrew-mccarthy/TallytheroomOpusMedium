# TallyTheRoom

See README.md for commands. Product scope and the build phases are in docs/plan.md.

## Layout
- `src/TallyTheRoom.Core`: entities, database, email queue. Shared by the API and worker.
- `src/TallyTheRoom.Api`: ASP.NET Core minimal API, one file per area in `Endpoints/`.
- `src/TallyTheRoom.Worker`: background jobs. PostgreSQL is the queue (`FOR UPDATE SKIP LOCKED`).
- `web`: React, TypeScript, Vite, Tailwind.
- `tests/TallyTheRoom.Tests`: runs the real API against a disposable PostgreSQL.

## Rules
- Every table owned by an organisation implements `IOrgScoped`, which filters it automatically. Child tables without `OrgId` need their own query filter (see `PasswordReset`).
- `IgnoreQueryFilters` is only for signed-out flows and the worker. Say why where it is used.
- Another organisation's data returns 404, never 403. Test this for every new endpoint.
- Money is stored in whole pence. Times are stored in UTC and shown in Europe/London.
- Emails are queued in the same transaction as the change that causes them, never sent from the API.
- Colours come only from `web/src/theme.css`. White text needs the `-strong` colours.
- Nothing may depend on a particular host. Configuration comes from environment variables.
- Tell the user before adding a new tool or service.
