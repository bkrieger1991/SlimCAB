FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json SlimCAB.slnx ./
COPY src/SlimCAB.Domain/SlimCAB.Domain.csproj src/SlimCAB.Domain/
COPY src/SlimCAB.Application/SlimCAB.Application.csproj src/SlimCAB.Application/
COPY src/SlimCAB.Infrastructure/SlimCAB.Infrastructure.csproj src/SlimCAB.Infrastructure/
COPY src/SlimCAB.Web/SlimCAB.Web.csproj src/SlimCAB.Web/
RUN dotnet restore src/SlimCAB.Web/SlimCAB.Web.csproj

COPY src/ src/
RUN dotnet publish src/SlimCAB.Web/SlimCAB.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app

RUN set -eux; \
    export DEBIAN_FRONTEND=noninteractive; \
    apt_opts='-o Acquire::http::No-Cache=true -o Acquire::BrokenProxy=true -o Acquire::Retries=3'; \
    for attempt in 1 2 3; do \
        rm -rf /var/lib/apt/lists/*; \
        if apt-get update $apt_opts \
            && apt-get upgrade -y --no-install-recommends $apt_opts \
            && apt-get install -y --no-install-recommends $apt_opts fonts-dejavu-core curl; then \
            break; \
        fi; \
        if [ "$attempt" -eq 3 ]; then \
            exit 1; \
        fi; \
        sleep 10; \
    done; \
    rm -rf /var/lib/apt/lists/*
RUN mkdir -p /data/keys && chown -R app:app /data && chmod 700 /data/keys
USER app

ENV ASPNETCORE_URLS=http://+:8080
ENV Database__Provider=Sqlite
ENV Database__ConnectionString="Data Source=/data/slimcab.db"
ENV Branding__CustomCssPath=/data/custom.css
ENV Security__DataProtectionKeysPath=/data/keys

EXPOSE 8080
VOLUME ["/data"]

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "SlimCAB.Web.dll"]
