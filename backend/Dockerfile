FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src

COPY BuergerbusAPI.csproj .
RUN dotnet restore BuergerbusAPI.csproj

COPY . .
RUN dotnet publish BuergerbusAPI.csproj -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7
WORKDIR /app
COPY --from=build /app/publish .

# The ASP.NET base image supplies the unprivileged application account.
USER app

EXPOSE 8080

ENTRYPOINT ["dotnet", "BuergerbusAPI.dll"]
