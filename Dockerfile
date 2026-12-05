# BLUFOR Planning: one image serves the web app and the API at /plan (BUILD-PLAN 2.1).
#   docker build -t blufor-planning .
# The web app is built into the API's wwwroot; ASP.NET serves both, so there is one origin and one CSP.

FROM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/pnpm-lock.yaml ./
RUN npx -y pnpm@10.11.0 install --frozen-lockfile
COPY web/ ./
RUN npx -y pnpm@10.11.0 build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY global.json ./
COPY milsim-platform/src/MilsimPlanning.Api/MilsimPlanning.Api.csproj milsim-platform/src/MilsimPlanning.Api/
RUN dotnet restore milsim-platform/src/MilsimPlanning.Api/MilsimPlanning.Api.csproj
COPY milsim-platform/src/MilsimPlanning.Api/ milsim-platform/src/MilsimPlanning.Api/
RUN dotnet publish milsim-platform/src/MilsimPlanning.Api/MilsimPlanning.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /web/dist ./wwwroot
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "MilsimPlanning.Api.dll"]
