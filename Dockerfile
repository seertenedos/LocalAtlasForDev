# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute AS build
WORKDIR /src
COPY global.json LocalAtlas.slnx ./
COPY src/LocalAtlas.Core/LocalAtlas.Core.csproj src/LocalAtlas.Core/
COPY src/LocalAtlas.Infrastructure/LocalAtlas.Infrastructure.csproj src/LocalAtlas.Infrastructure/
COPY src/LocalAtlas.Web/LocalAtlas.Web.csproj src/LocalAtlas.Web/
RUN dotnet restore src/LocalAtlas.Web/LocalAtlas.Web.csproj
COPY src/ src/
RUN dotnet publish src/LocalAtlas.Web/LocalAtlas.Web.csproj -c Release --no-restore -o /out

# Chiseled: no shell, no package manager, non-root user "app".
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled AS final
WORKDIR /app
COPY --from=build /out .
# Not 8080: mongot's health endpoint uses it, and this container shares mongod's network namespace.
ENV ASPNETCORE_HTTP_PORTS=5080
EXPOSE 5080
ENTRYPOINT ["dotnet", "LocalAtlas.Web.dll"]
