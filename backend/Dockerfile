# EnviroMapper API (ASP.NET Core). Build context: backend/
#   docker build -t enviromapper/api backend
# Listens on 8081 (ASPNETCORE_HTTP_PORTS), every route under /api. Configuration: Program.cs.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY EnviroMapper.slnx ./
COPY src/EnviroMapper.Contracts/EnviroMapper.Contracts.csproj src/EnviroMapper.Contracts/
COPY src/EnviroMapper.Api/EnviroMapper.Api.csproj src/EnviroMapper.Api/
RUN dotnet restore src/EnviroMapper.Api/EnviroMapper.Api.csproj
COPY src/EnviroMapper.Contracts/ src/EnviroMapper.Contracts/
COPY src/EnviroMapper.Api/ src/EnviroMapper.Api/
ARG VERSION=0.0.0
RUN dotnet publish src/EnviroMapper.Api/EnviroMapper.Api.csproj -c Release -o /app --no-restore -p:Version=$VERSION

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_HTTP_PORTS=8081
EXPOSE 8081
USER $APP_UID
ENTRYPOINT ["dotnet", "EnviroMapper.Api.dll"]
