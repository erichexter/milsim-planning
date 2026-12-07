# BLUFOR Planning: one image serves the web app and the API at /plan (BUILD-PLAN 2.1).
#   docker build -t blufor-planning .
# The web app is built into the API's wwwroot; ASP.NET serves both, so there is one origin and one CSP.

FROM node:22-alpine AS web
WORKDIR /web
# web/.npmrc points the @erichexter scope at GitHub Packages and reads the token from NODE_AUTH_TOKEN
# (#1046). The token arrives as a BuildKit secret, so it is never in a layer, the image history or the
# build log. Pass it with `--secret id=node_auth_token,env=NODE_AUTH_TOKEN` (docker-compose.yml and
# deploy/wolf-prime/publish.sh do). The build step needs the variable SET, because pnpm reads .npmrc on
# every command, but it downloads nothing, so a placeholder value is enough.
COPY web/package.json web/pnpm-lock.yaml web/.npmrc ./
RUN --mount=type=secret,id=node_auth_token \
    NODE_AUTH_TOKEN="$(cat /run/secrets/node_auth_token)" npx -y pnpm@10.11.0 install --frozen-lockfile
COPY web/ ./
RUN NODE_AUTH_TOKEN=not-needed-after-install npx -y pnpm@10.11.0 build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY global.json ./
# BOTH csproj files, or the restore layer cannot see the project reference (#1000).
#
# The API references MilsimPlanning.Import. A restore that copies only the API csproj fails with
# MSB9008 "referenced project does not exist", and the publish then fails with CS0234 on the
# namespace. My local build and the API tests both build from the full tree, so only the image
# build sees it -- which is the whole reason to build the image before pushing.
COPY milsim-platform/src/MilsimPlanning.Api/MilsimPlanning.Api.csproj milsim-platform/src/MilsimPlanning.Api/
COPY milsim-platform/src/MilsimPlanning.Import/MilsimPlanning.Import.csproj milsim-platform/src/MilsimPlanning.Import/
RUN dotnet restore milsim-platform/src/MilsimPlanning.Api/MilsimPlanning.Api.csproj
# The one fixture (#985), embedded into the API so the dev seed, the fake Tracking and the
# Playwright specs all describe the same two people. Embedded rather than read from disk at
# runtime: a missing file would then be a startup failure in an environment nobody is watching.
COPY fixtures/ fixtures/
COPY milsim-platform/src/MilsimPlanning.Import/ milsim-platform/src/MilsimPlanning.Import/
COPY milsim-platform/src/MilsimPlanning.Api/ milsim-platform/src/MilsimPlanning.Api/
RUN dotnet publish milsim-platform/src/MilsimPlanning.Api/MilsimPlanning.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /web/dist ./wwwroot
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    Files__Root=/data/files

# The uploads folder, created in the image and owned by the user the container runs as (app, uid 1654).
#
# Two reasons it belongs here rather than in a compose file. A Docker named volume mounted over a path
# that does not exist in the image is created owned by root, which uid 1654 cannot write to; created
# here, the volume inherits this ownership instead. And without a Files__Root at all the app fell back
# to /app/uploads, which is root-owned because the build COPYs into it as root, so uploads could never
# work in the dev or end-to-end stack. Nothing noticed, because the health check did not look at the
# folder until now (M0 review M4).
# /data/keys holds the Data Protection key ring that seals the sender's Tracking token (#1049). It is
# created here for the same ownership reason as the uploads folder. A deployment must MOUNT a volume on it
# and set DataProtection__KeysPath=/data/keys: without the mount the keys die with the container, and
# Production refuses to store a token until the setting is there.
RUN mkdir -p /data/files /data/keys && chown -R app:app /data

USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "MilsimPlanning.Api.dll"]
