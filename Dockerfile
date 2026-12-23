# syntax=docker/dockerfile:1.6

# Stage 1 — build Vue SPA
FROM node:lts-alpine AS client-build
WORKDIR /client
COPY src/ImmichPublicProxy.Client/package*.json ./
RUN npm ci
COPY src/ImmichPublicProxy.Client/ ./
# Build into /server-wwwroot so stage 2 can copy it independently.
RUN npx vite build --outDir /server-wwwroot --emptyOutDir

# Stage 2 — build .NET server
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS server-build
WORKDIR /src
COPY ImmichPublicProxy.slnx ./
COPY src/ImmichPublicProxy.Server/ ./src/ImmichPublicProxy.Server/
COPY tests/ ./tests/
RUN dotnet restore src/ImmichPublicProxy.Server/ImmichPublicProxy.Server.csproj
COPY --from=client-build /server-wwwroot ./src/ImmichPublicProxy.Server/wwwroot
RUN dotnet publish src/ImmichPublicProxy.Server/ImmichPublicProxy.Server.csproj \
    -c Release \
    -o /app \
    --no-restore \
    /p:UseAppHost=false

# Stage 3 — runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app
RUN addgroup -S ipp && adduser -S ipp -G ipp \
    && mkdir -p /data/keys \
    && chown -R ipp:ipp /data
COPY --from=server-build --chown=ipp:ipp /app ./
USER ipp
ENV ASPNETCORE_URLS=http://+:3000
ENV Ipp__DataProtectionKeysPath=/data/keys
ENV DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 3000
ENTRYPOINT ["dotnet", "ImmichPublicProxy.Server.dll"]
