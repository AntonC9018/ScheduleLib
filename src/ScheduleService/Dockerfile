# Built from the repository's root: docker build -f src/ScheduleService/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /repo
COPY . .
RUN dotnet publish src/ScheduleService/ScheduleService.csproj --configuration Release --output /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
RUN install --directory --owner=$APP_UID --group=$APP_UID --mode=700 /state
USER $APP_UID
ENV ScheduleService__DataDirectory=/state
VOLUME /state
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=10s --start-period=2m \
    CMD ["dotnet", "ScheduleService.dll", "health", "http://localhost:8080/health/ready"]
ENTRYPOINT ["dotnet", "ScheduleService.dll"]
