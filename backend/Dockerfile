FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY BuergerbusAPI.csproj .
RUN dotnet restore BuergerbusAPI.csproj

COPY . .
RUN dotnet publish BuergerbusAPI.csproj -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .

# The ASP.NET base image supplies the unprivileged application account.
USER app

EXPOSE 8080

ENTRYPOINT ["dotnet", "BuergerbusAPI.dll"]
