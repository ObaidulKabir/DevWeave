# Build context: repo root.  docker build -f src/DevWeave.Api/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props DevWeave.sln VERSION ./
COPY src/ src/
# The DevWeave version and commit are computed outside (no .git here) and stamped into the assemblies.
ARG DEVWEAVE_VERSION=
ARG BUILD_COMMIT=unknown
RUN dotnet publish src/DevWeave.Api/DevWeave.Api.csproj -c Release -o /app --no-self-contained     "-p:DevWeaveVersion=${DEVWEAVE_VERSION}" "-p:SourceRevisionId=${BUILD_COMMIT}"

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# Links this package to the repository so the workflow token is allowed to push it.
LABEL org.opencontainers.image.source="https://github.com/ObaidulKabir/DevWeave"
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
# Reported by GET /version so an owner can tell which build is running (docker compose passes BUILD_COMMIT).
ARG BUILD_COMMIT=unknown
ENV DEVWEAVE_BUILD_COMMIT=$BUILD_COMMIT
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "DevWeave.Api.dll"]
