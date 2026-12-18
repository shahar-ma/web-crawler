FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
# Central package versions and shared build settings live in backend/, above the projects.
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/
COPY backend/src/UrlCrawler.Domain/UrlCrawler.Domain.csproj backend/src/UrlCrawler.Domain/
COPY backend/src/UrlCrawler.Infrastructure/UrlCrawler.Infrastructure.csproj backend/src/UrlCrawler.Infrastructure/
COPY backend/src/UrlCrawler.Api/UrlCrawler.Api.csproj backend/src/UrlCrawler.Api/
RUN dotnet restore backend/src/UrlCrawler.Api/UrlCrawler.Api.csproj
COPY backend/src/ backend/src/
RUN dotnet publish backend/src/UrlCrawler.Api/UrlCrawler.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
RUN apt-get update && \
    apt-get upgrade -y --only-upgrade libc6 libc-bin && \
    rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "UrlCrawler.Api.dll"]
