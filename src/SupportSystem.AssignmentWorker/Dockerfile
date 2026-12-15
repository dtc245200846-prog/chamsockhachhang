FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/SupportSystem.Shared/SupportSystem.Shared.csproj src/SupportSystem.Shared/
COPY src/SupportSystem.AssignmentWorker/SupportSystem.AssignmentWorker.csproj src/SupportSystem.AssignmentWorker/
RUN dotnet restore src/SupportSystem.AssignmentWorker/SupportSystem.AssignmentWorker.csproj

COPY src/SupportSystem.Shared/ src/SupportSystem.Shared/
COPY src/SupportSystem.AssignmentWorker/ src/SupportSystem.AssignmentWorker/
RUN dotnet publish src/SupportSystem.AssignmentWorker/SupportSystem.AssignmentWorker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "SupportSystem.AssignmentWorker.dll"]
