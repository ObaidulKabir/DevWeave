# Build context: repo root.  docker build -f src/DevWeave.Workers/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props DevWeave.sln VERSION ./
COPY src/ src/
# The DevWeave version and commit are computed outside (no .git here) and stamped into the assemblies.
ARG DEVWEAVE_VERSION=
ARG BUILD_COMMIT=unknown
RUN dotnet publish src/DevWeave.Workers/DevWeave.Workers.csproj -c Release -o /app --no-self-contained     "-p:DevWeaveVersion=${DEVWEAVE_VERSION}" "-p:SourceRevisionId=${BUILD_COMMIT}"

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
# Links this package to the repository so the workflow token is allowed to push it.
LABEL org.opencontainers.image.source="https://github.com/ObaidulKabir/DevWeave"
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "DevWeave.Workers.dll"]
