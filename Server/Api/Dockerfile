FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:80
EXPOSE 80

# Build context is the repository root, not Server/: the package versions live in the root
# Directory.Packages.props (Central Package Management) and the names in Directory.Build.props.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["Server/Directory.Build.props", "Server/"]
COPY ["Server/Api/Api.csproj", "Server/Api/"]
COPY ["Server/Domain/Domain.csproj", "Server/Domain/"]
COPY ["Server/Infrastructure/Infrastructure.csproj", "Server/Infrastructure/"]

RUN --mount=type=secret,id=nugetconfig \
    dotnet restore "Server/Api/Api.csproj" --configfile /run/secrets/nugetconfig

COPY ["Server/", "Server/"]

WORKDIR "/src/Server/Api"
RUN dotnet publish "Api.csproj" -c Release -o /app/publish --no-restore

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Gaeco.Mcp.Api.dll"]
