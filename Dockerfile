FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ["Santa.sln", "./"]
COPY ["src/Santa.Api/Santa.Api.csproj", "src/Santa.Api/"]
COPY ["tests/Santa.Api.Tests/Santa.Api.Tests.csproj", "tests/Santa.Api.Tests/"]
RUN dotnet restore src/Santa.Api/Santa.Api.csproj

COPY src/Santa.Api ./src/Santa.Api
RUN dotnet publish src/Santa.Api/Santa.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "Santa.Api.dll"]
