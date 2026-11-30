# Build context: repo root.  docker build -f src/DevWeave.Api/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props DevWeave.sln ./
COPY src/ src/
RUN dotnet publish src/DevWeave.Api/DevWeave.Api.csproj -c Release -o /app --no-self-contained

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
# Reported by GET /version so an owner can tell which build is running (docker compose passes BUILD_COMMIT).
ARG BUILD_COMMIT=unknown
ENV DEVWEAVE_BUILD_COMMIT=$BUILD_COMMIT
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "DevWeave.Api.dll"]
