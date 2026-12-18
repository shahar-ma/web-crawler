FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
# Central package versions and shared build settings live in backend/, above the projects.
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/
COPY backend/src/UrlCrawler.Domain/UrlCrawler.Domain.csproj backend/src/UrlCrawler.Domain/
COPY backend/src/UrlCrawler.Infrastructure/UrlCrawler.Infrastructure.csproj backend/src/UrlCrawler.Infrastructure/
COPY backend/src/UrlCrawler.Worker/UrlCrawler.Worker.csproj backend/src/UrlCrawler.Worker/
RUN dotnet restore backend/src/UrlCrawler.Worker/UrlCrawler.Worker.csproj
COPY backend/src/ backend/src/
RUN dotnet publish backend/src/UrlCrawler.Worker/UrlCrawler.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
RUN apt-get update && \
    apt-get upgrade -y --only-upgrade libc6 libc-bin && \
    rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "UrlCrawler.Worker.dll"]
