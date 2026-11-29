FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY backend/Directory.Build.props backend/Directory.Packages.props ./backend/
COPY backend/src/Shared/OnlineBanking.Shared/OnlineBanking.Shared.csproj ./backend/src/Shared/OnlineBanking.Shared/
COPY backend/src/Monolith/OnlineBanking.Infrastructure/OnlineBanking.Infrastructure.csproj ./backend/src/Monolith/OnlineBanking.Infrastructure/
COPY backend/src/Monolith/OnlineBanking.Module.Clients/OnlineBanking.Module.Clients.csproj ./backend/src/Monolith/OnlineBanking.Module.Clients/
COPY backend/src/Monolith/OnlineBanking.Module.Accounts/OnlineBanking.Module.Accounts.csproj ./backend/src/Monolith/OnlineBanking.Module.Accounts/
COPY backend/src/Monolith/OnlineBanking.Module.Transactions/OnlineBanking.Module.Transactions.csproj ./backend/src/Monolith/OnlineBanking.Module.Transactions/
COPY backend/src/Monolith/OnlineBanking.Module.Notifications/OnlineBanking.Module.Notifications.csproj ./backend/src/Monolith/OnlineBanking.Module.Notifications/
COPY backend/src/Monolith/OnlineBanking.Persistence/OnlineBanking.Persistence.csproj ./backend/src/Monolith/OnlineBanking.Persistence/
COPY backend/src/Monolith/OnlineBanking.Api/OnlineBanking.Api.csproj ./backend/src/Monolith/OnlineBanking.Api/

RUN dotnet restore backend/src/Monolith/OnlineBanking.Api/OnlineBanking.Api.csproj

COPY backend/src/ ./backend/src/

RUN dotnet publish backend/src/Monolith/OnlineBanking.Api/OnlineBanking.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

COPY --from=build --chown=$APP_UID:$APP_UID /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
STOPSIGNAL SIGTERM

HEALTHCHECK --interval=15s --timeout=5s --start-period=20s --retries=3 \
    CMD ["dotnet", "OnlineBanking.Api.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "OnlineBanking.Api.dll"]
