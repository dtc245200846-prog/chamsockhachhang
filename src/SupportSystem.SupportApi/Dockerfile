FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/SupportSystem.Shared/SupportSystem.Shared.csproj src/SupportSystem.Shared/
COPY src/SupportSystem.SupportApi/SupportSystem.SupportApi.csproj src/SupportSystem.SupportApi/
RUN dotnet restore src/SupportSystem.SupportApi/SupportSystem.SupportApi.csproj

COPY src/SupportSystem.Shared/ src/SupportSystem.Shared/
COPY src/SupportSystem.SupportApi/ src/SupportSystem.SupportApi/
RUN dotnet publish src/SupportSystem.SupportApi/SupportSystem.SupportApi.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "SupportSystem.SupportApi.dll"]
