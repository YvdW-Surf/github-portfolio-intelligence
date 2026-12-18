FROM node:24-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /app
COPY global.json Directory.*.props ./
COPY src/ src/
RUN dotnet restore src/Portfolio.Api --locked-mode
RUN dotnet publish src/Portfolio.Api -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /out ./
COPY --from=web /web/dist ./wwwroot
# Holds the keys that protect the sign-in cookies; a new volume takes over this owner.
RUN mkdir /keys && chown $APP_UID /keys
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=60s --start-interval=2s CMD ["dotnet", "Portfolio.Api.dll", "--health"]
ENTRYPOINT ["dotnet", "Portfolio.Api.dll"]
