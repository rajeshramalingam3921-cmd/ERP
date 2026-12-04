# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Rajex.sln ./
COPY src/Rajex.Domain/Rajex.Domain.csproj src/Rajex.Domain/
COPY src/Rajex.Infrastructure/Rajex.Infrastructure.csproj src/Rajex.Infrastructure/
COPY src/Rajex.Api/Rajex.Api.csproj src/Rajex.Api/
RUN dotnet restore src/Rajex.Api/Rajex.Api.csproj
COPY src/ src/
RUN dotnet publish src/Rajex.Api/Rajex.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
# Non-root user provided by the base image.
USER app
ENTRYPOINT ["dotnet", "Rajex.Api.dll"]
