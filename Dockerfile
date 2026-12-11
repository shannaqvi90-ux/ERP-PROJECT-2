# syntax=docker/dockerfile:1
# The one deployable: ASP.NET Core host serving the API and the built single-page app.

FROM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
# extra_ca: CA certificates for networks that re-terminate TLS (empty on an ordinary machine).
RUN --mount=type=secret,id=extra_ca,target=/run/secrets/extra_ca --mount=type=cache,target=/root/.npm \
    if [ -s /run/secrets/extra_ca ]; then export NODE_EXTRA_CA_CERTS=/run/secrets/extra_ca; fi; \
    npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run check && npm run build

# The screens' string files alone: the reports module embeds them so printed documents use the
# very texts the screens show (a change to a screen's code does not rebuild the server).
FROM node:22-alpine AS strings
COPY web/src/modules/ /modules/
RUN cd /modules && mkdir /strings && for d in */i18n; do mkdir -p "/strings/$d" && cp "$d"/*.json "/strings/$d/"; done

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN --mount=type=secret,id=extra_ca,target=/run/secrets/extra_ca --mount=type=cache,target=/root/.nuget/packages \
    if [ -s /run/secrets/extra_ca ]; then cat /run/secrets/extra_ca >>/etc/ssl/certs/ca-certificates.crt; fi; \
    dotnet restore src/Host/Erp.Host/Erp.Host.csproj
COPY --from=strings /strings/ web/src/modules/
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish src/Host/Erp.Host/Erp.Host.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
COPY --from=web /web/dist ./wwwroot
# The platform operator console's page (p17) is served only by the console's own process (operator-root), never by the
# workspaces' application: each web root keeps only its own page (the shared, fingerprinted assets hold code, no data).
COPY --from=web /web/dist ./operator-root
RUN rm -f wwwroot/operator.html operator-root/index.html
# PGGSSENCMODE=disable: the database is reached without Kerberos; without it Npgsql probes for
# GSS encryption and the runtime prints a missing libgssapi_krb5 error on every start.
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    PGGSSENCMODE=disable \
    ASPNETCORE_ENVIRONMENT=Production
# The attachments and exports volumes (compose mounts them at /data/attachments and /data/exports): owned by the application user, so a new
# named volume starts writable by it.
RUN mkdir -p /data/attachments /data/exports && chown app:app /data/attachments /data/exports
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Erp.Host.dll"]
