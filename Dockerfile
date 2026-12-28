# syntax=docker/dockerfile:1

# ==============================================================================
# Stage 1: Build & Publish Renmei.WebApi (.NET 10 SDK)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Sao chép cấu hình Central Package Management & project files trước để tối ưu cache tầng NuGet
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Renmei.Domain/Renmei.Domain.csproj src/Renmei.Domain/
COPY src/Renmei.Application/Renmei.Application.csproj src/Renmei.Application/
COPY src/Renmei.Infrastructure/Renmei.Infrastructure.csproj src/Renmei.Infrastructure/
COPY src/Renmei.WebApi/Renmei.WebApi.csproj src/Renmei.WebApi/

RUN dotnet restore src/Renmei.WebApi/Renmei.WebApi.csproj

# Sao chép mã nguồn các tầng thuộc WebApi và biên dịch bản Release (TreatWarningsAsErrors=true)
COPY src/Renmei.Domain/ src/Renmei.Domain/
COPY src/Renmei.Application/ src/Renmei.Application/
COPY src/Renmei.Infrastructure/ src/Renmei.Infrastructure/
COPY src/Renmei.WebApi/ src/Renmei.WebApi/

RUN dotnet publish src/Renmei.WebApi/Renmei.WebApi.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

# ==============================================================================
# Stage 2: Production Runtime (.NET 10 ASP.NET Runtime, non-root APP_UID)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Cài curl tối giản cho container HEALTHCHECK và cấp quyền thư mục logs cho tài khoản non-root $APP_UID
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /app/logs \
    && chown -R "$APP_UID":"$APP_UID" /app

COPY --from=build --chown=$APP_UID:$APP_UID /app/publish ./

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true

EXPOSE 8080
USER $APP_UID

HEALTHCHECK --interval=15s --timeout=5s --start-period=15s --retries=5 \
    CMD curl -fsS http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["dotnet", "Renmei.WebApi.dll"]
