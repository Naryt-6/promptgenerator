# Build: docker build -t promptforge-server ./server
# Run:   docker run -p 8080:8080 -e GEMINI_API_KEY=... -e Firebase__ProjectId=... promptforge-server
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props PromptForge.sln ./
COPY src/PromptForge.Core/PromptForge.Core.csproj src/PromptForge.Core/
COPY src/PromptForge.Infrastructure/PromptForge.Infrastructure.csproj src/PromptForge.Infrastructure/
COPY src/PromptForge.Web/PromptForge.Web.csproj src/PromptForge.Web/
RUN dotnet restore src/PromptForge.Web/PromptForge.Web.csproj
COPY src/ src/
# No --no-restore: the restore above runs before the .razor files are copied, so the SDK skips the package that
# ships _framework/blazor.web.js. Restoring again here (fast, packages are cached) picks it up.
RUN dotnet publish src/PromptForge.Web/PromptForge.Web.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "PromptForge.Web.dll"]
