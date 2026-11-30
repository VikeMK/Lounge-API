# syntax=docker/dockerfile:1

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first so the package layer is cached between code changes
COPY src/Lounge.Web/Lounge.Web.csproj src/Lounge.Web/
RUN dotnet restore src/Lounge.Web/Lounge.Web.csproj

COPY . .
# LibraryManager.Build pulls client-side libs (libman.json) during this step, so the build needs internet
RUN dotnet publish src/Lounge.Web/Lounge.Web.csproj -c Release -o /app/publish --no-restore

# ---------- EF Core migrations bundle ----------
FROM build AS bundle
RUN dotnet tool install --global dotnet-ef --version 10.0.10
ENV PATH="${PATH}:/root/.dotnet/tools"
RUN dotnet ef migrations bundle \
      --project src/Lounge.Web/Lounge.Web.csproj \
      --configuration Release \
      --output /app/efbundle

# ---------- migrator (one-shot: applies migrations, then exits) ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS migrator
WORKDIR /app
COPY --from=bundle /app/efbundle .
COPY --from=build /app/publish/appsettings*.json ./
# Retries because right after SQL Server restarts, an existing database can briefly refuse connections even though
# it's ONLINE. EF then thinks it doesn't exist, tries CREATE DATABASE and fails with "already exists".
# A later attempt finds the database and migrates normally.
ENTRYPOINT ["sh", "-c", "for i in 1 2 3 4 5 6; do ./efbundle --connection \"$ConnectionStrings__DefaultConnection\" && exit 0; echo \"Migration attempt $i failed, retrying in 10s...\"; sleep 10; done; echo 'Migrations failed after 6 attempts'; exit 1"]

# ---------- runtime (default target) ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Lounge.Web.dll"]
