# ---- build stage: full SDK, compiles the app ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, in its own layer, so dependencies are cached
# unless the .csproj changes.
COPY src/HelloApi/HelloApi.csproj src/HelloApi/
RUN dotnet restore src/HelloApi/HelloApi.csproj

COPY src/ src/
RUN dotnet publish src/HelloApi/HelloApi.csproj -c Release -o /app --no-restore

# ---- runtime stage: no SDK, no shell, non-root ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "HelloApi.dll"]
