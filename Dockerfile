# syntax=docker/dockerfile:1
# Base images are pinned by digest (each covers amd64 and arm64); Dependabot raises the digests when they are rebuilt.
FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src
COPY global.json DbOversight.slnx ./
COPY src/DbOversight.Core/DbOversight.Core.csproj src/DbOversight.Core/
COPY src/DbOversight.Infrastructure/DbOversight.Infrastructure.csproj src/DbOversight.Infrastructure/
COPY src/DbOversight.Web/DbOversight.Web.csproj src/DbOversight.Web/
RUN dotnet restore src/DbOversight.Web/DbOversight.Web.csproj
COPY src/ src/
RUN dotnet publish src/DbOversight.Web/DbOversight.Web.csproj -c Release -o /out

# MongoDB Database Tools for the Backups page: mongodump and mongorestore, built for this Ubuntu release.
# They link libgssapi_krb5, which the chiseled runtime lacks, so that library and the ones it pulls in are
# copied beside them. glibc itself is left out: the runtime image has its own.
# The copied libraries' package records go along (dpkg-status), or a vulnerability scan would not know they are there.
FROM ubuntu:26.04@sha256:a8417def3fc37c2d8cf513fe69ef871d415a45a27847779fae461c5047710edd AS mongotools
ARG TARGETARCH
ARG MONGODB_TOOLS_VERSION=100.20.1
RUN apt-get update \
 && apt-get install -y --no-install-recommends ca-certificates curl libgssapi-krb5-2 \
 && arch=$([ "$TARGETARCH" = "arm64" ] && echo arm64 || echo x86_64) \
 && curl -fsSL "https://fastdl.mongodb.org/tools/db/mongodb-database-tools-ubuntu2604-${arch}-${MONGODB_TOOLS_VERSION}.tgz" | tar -xz -C /tmp \
 && mkdir -p /opt/mongodb-tools/bin /opt/mongodb-tools/lib /backups \
 && cp /tmp/mongodb-database-tools-*/bin/mongodump /tmp/mongodb-database-tools-*/bin/mongorestore /opt/mongodb-tools/bin/ \
 && cp /tmp/mongodb-database-tools-*/LICENSE.md /tmp/mongodb-database-tools-*/THIRD-PARTY-NOTICES /opt/mongodb-tools/ \
 && ldd /opt/mongodb-tools/bin/mongodump /opt/mongodb-tools/bin/mongorestore \
    | awk '/=>/ { print $3 }' \
    | grep -vE '/(libc|libm|libpthread|libdl|librt|libresolv|ld-linux[^/]*)\.so' \
    | sort -u | xargs -r -I{} cp -L {} /opt/mongodb-tools/lib/ \
 && mkdir /dpkg-status \
 && for lib in /opt/mongodb-tools/lib/*; do \
      pkg=$(dpkg -S "$(realpath /usr/lib/*-linux-gnu/"$(basename "$lib")")" | cut -d: -f1) \
      && dpkg-query -s "$pkg" > "/dpkg-status/$pkg" || exit 1; \
    done \
 && ls /opt/mongodb-tools/lib /dpkg-status

# Chiseled: no shell, no package manager, non-root user "app".
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled@sha256:a6fc620aae47a926d932f1e076c5f0e97028e39ae3619ddffb8bdc7570b163d4 AS final
WORKDIR /app
COPY --from=build /out .
COPY --from=mongotools /opt/mongodb-tools /opt/mongodb-tools
COPY --from=mongotools /dpkg-status /var/lib/dpkg/status.d
# Owned by the app user (1654) so a fresh backups volume, which copies this folder, is writable.
COPY --from=mongotools --chown=1654:1654 /backups /backups
ENV DbOversight__Backups__ToolsDirectory=/opt/mongodb-tools/bin \
    DbOversight__Backups__ToolsLibraryDirectory=/opt/mongodb-tools/lib \
    DbOversight__Backups__Directory=/backups
# Not 8080: mongot's health endpoint uses it, and this container shares its network namespace.
ENV ASPNETCORE_HTTP_PORTS=5080
EXPOSE 5080
ENTRYPOINT ["dotnet", "DbOversight.Web.dll"]
