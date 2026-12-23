# One file, two images:
#   docker build --target web .      the API, which also serves the web app
#   docker build --target worker .   the background worker
FROM node:22-alpine AS frontend
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src
COPY Directory.Build.props ./
COPY src/TallyTheRoom.Core/*.csproj src/TallyTheRoom.Core/
COPY src/TallyTheRoom.Api/*.csproj src/TallyTheRoom.Api/
COPY src/TallyTheRoom.Worker/*.csproj src/TallyTheRoom.Worker/
RUN dotnet restore src/TallyTheRoom.Api && dotnet restore src/TallyTheRoom.Worker
COPY src/ src/
RUN dotnet publish src/TallyTheRoom.Api -c Release --no-restore -o /out/web \
 && dotnet publish src/TallyTheRoom.Worker -c Release --no-restore -o /out/worker

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS worker
WORKDIR /app
COPY --from=backend /out/worker ./
USER $APP_UID
ENTRYPOINT ["dotnet", "TallyTheRoom.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS web
WORKDIR /app
COPY --from=backend /out/web ./
COPY --from=frontend /web/dist ./wwwroot
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "TallyTheRoom.Api.dll"]
