FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY sistema-gestor-de-tiquetes-aereos.csproj .
RUN dotnet restore sistema-gestor-de-tiquetes-aereos.csproj
COPY . .
RUN dotnet publish sistema-gestor-de-tiquetes-aereos.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "sistema-gestor-de-tiquetes-aereos.dll"]
