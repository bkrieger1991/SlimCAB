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

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get upgrade -y --no-install-recommends \
    && apt-get install -y --no-install-recommends fonts-dejavu-core curl \
    && rm -rf /var/lib/apt/lists/*
RUN mkdir -p /data && chown -R app:app /data /app
USER app

ENV ASPNETCORE_URLS=http://+:8080
ENV Database__Provider=Sqlite
ENV Database__ConnectionString="Data Source=/data/slimcab.db"

EXPOSE 8080
VOLUME ["/data"]

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "SlimCAB.Web.dll"]
