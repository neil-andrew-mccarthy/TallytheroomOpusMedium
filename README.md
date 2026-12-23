# TallyTheRoom

Registration and lead management for small UK training companies.

## Run it locally

You need Docker Desktop, the .NET 10 SDK and Node 22.

**The whole app, as it runs when hosted**

```
docker compose --profile app up -d --build
```

- App: http://localhost:8080
- Test mailbox: http://localhost:8025 (every email lands here; none reach real people)

**For development, with instant reload.** Use one terminal for each of the last three commands.

```
docker compose up -d
dotnet watch --project src/TallyTheRoom.Api
dotnet watch --project src/TallyTheRoom.Worker
npm --prefix web run dev
```

Run `npm --prefix web install` first if you have not done so. Then open http://localhost:5173.

`docker compose --profile app down` stops everything and keeps your data. Adding `-v` deletes the local database.

## Test it

```
dotnet test
npm --prefix web test
```

The .NET tests start their own temporary database, so Docker must be running. They never touch your local data.

## Change the database

Edit the entities in `src/TallyTheRoom.Core`, then:

```
dotnet tool restore
dotnet ef migrations add DescribeTheChange -p src/TallyTheRoom.Core -s src/TallyTheRoom.Api -o Data/Migrations
```

In PowerShell, set `$env:ASPNETCORE_ENVIRONMENT = 'Development'` first. The API applies new migrations when it starts.

## Host it

The `Dockerfile` builds two images, `web` (the API, which also serves the web app) and `worker`. Any host that runs containers and PostgreSQL will do. `.env.example` lists the settings.
