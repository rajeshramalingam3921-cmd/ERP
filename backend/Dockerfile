# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Rajex.sln ./
COPY src/Rajex.Domain/Rajex.Domain.csproj src/Rajex.Domain/
COPY src/Rajex.Infrastructure/Rajex.Infrastructure.csproj src/Rajex.Infrastructure/
COPY src/Rajex.Api/Rajex.Api.csproj src/Rajex.Api/
# Optional: a build host behind a TLS-inspecting proxy passes its CA bundle as the build secret "build_ca"
# (scripts/build-images.sh: RAJEX_BUILD_CA). It is used for this step only and never stored in an image layer.
RUN --mount=type=secret,id=build_ca,required=false \
    if [ -s /run/secrets/build_ca ]; then export SSL_CERT_FILE=/run/secrets/build_ca; fi; \
    dotnet restore src/Rajex.Api/Rajex.Api.csproj
COPY src/ src/
RUN dotnet publish src/Rajex.Api/Rajex.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
# Attachment folder, owned by the non-root user so a fresh named volume mounted here is writable.
RUN mkdir -p /data/attachments && chown app:app /data/attachments
LABEL org.opencontainers.image.title="rajex-api"
# Non-root user provided by the base image.
USER app
ENTRYPOINT ["dotnet", "Rajex.Api.dll"]
