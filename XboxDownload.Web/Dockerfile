# syntax=docker/dockerfile:1
# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

COPY XboxDownload.Web.csproj ./
COPY . .

# linux-musl RID follows the target platform so amd64 / arm64 NAS both work.
ARG TARGETARCH=amd64
RUN case "$TARGETARCH" in \
        arm64) RID=linux-musl-arm64 ;; \
        arm)   RID=linux-musl-arm ;; \
        *)     RID=linux-musl-x64 ;; \
    esac; \
    dotnet publish XboxDownload.Web.csproj \
        -c Release \
        -r "$RID" \
        --self-contained true \
        -p:PublishSingleFile=true \
        -p:PublishTrimmed=true \
        -p:EnableCompressionInSingleFile=true \
        -p:DebugType=None \
        -p:DebugSymbols=false \
        -o /out

# ---------- runtime ----------
# runtime-deps only carries the native prerequisites (musl, openssl, libstdc++);
# the .NET runtime itself is inside the single self-contained binary.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-alpine AS runtime

RUN apk add --no-cache tzdata

WORKDIR /app
COPY --from=build /out/ ./

ENV CONFIG_DIR=/config \
    TZ=Asia/Shanghai \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_TieredPGO=1

EXPOSE 53/udp
EXPOSE 80/tcp
EXPOSE 8080/tcp

VOLUME ["/config"]

HEALTHCHECK --interval=30s --timeout=3s --start-period=10s \
    CMD wget -qO- http://127.0.0.1:8080/healthz >/dev/null || exit 1

LABEL org.opencontainers.image.title="XboxDownload Web" \
      org.opencontainers.image.description="Headless Xbox download accelerator with web UI (DNS + HTTP 302)" \
      org.opencontainers.image.source="https://github.com/skydevil88/XboxDownload"

ENTRYPOINT ["./XboxDownload.Web"]
