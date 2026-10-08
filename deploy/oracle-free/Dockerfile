FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

COPY src/Wardrobe.Domain/Wardrobe.Domain.csproj src/Wardrobe.Domain/
COPY src/Wardrobe.Today/Wardrobe.Today.csproj src/Wardrobe.Today/
COPY src/Wardrobe.Contracts/Wardrobe.Contracts.csproj src/Wardrobe.Contracts/
COPY src/Wardrobe.Web/Wardrobe.Web.csproj src/Wardrobe.Web/
COPY src/Wardrobe.Api/Wardrobe.Api.csproj src/Wardrobe.Api/
RUN dotnet restore src/Wardrobe.Api/Wardrobe.Api.csproj

COPY src/ src/
RUN dotnet publish src/Wardrobe.Api/Wardrobe.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /out \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /out/ ./
RUN apk add --no-cache tzdata \
    && mkdir -p /var/lib/wardrobe/photos \
    && chown -R "$APP_UID":"$APP_UID" /var/lib/wardrobe
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Wardrobe.Api.dll"]
