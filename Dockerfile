# One image for each host: docker build --target identity, platform or web.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS source
WORKDIR /src
COPY global.json NuGet.Config Directory.Build.props ./
COPY src/ src/
# The client of the pages is generated from this document.
COPY docs/api/ docs/api/

FROM source AS build-identity
RUN dotnet publish src/Deydotci.Identity/Deydotci.Identity.csproj -c Release -o /app

# Wolverine writes the code of its handlers and endpoints to Internal/Generated, and the second build compiles it into the host. That
# build leaves the compiler out. Writing the code opens no connection, but the host needs an issuer's address before it can start.
FROM source AS build-platform
RUN Identity__Issuer=https://unused.invalid dotnet run --project src/Deydotci.Platform/Deydotci.Platform.csproj -c Release --no-launch-profile -- codegen write
RUN dotnet publish src/Deydotci.Platform/Deydotci.Platform.csproj -c Release -p:HandlersCompiledIn=true -o /app

# The pages become one native executable, which needs a linker here and no .NET runtime later.
FROM source AS build-web
RUN apt-get update && apt-get install -y --no-install-recommends clang zlib1g-dev
RUN dotnet publish src/Deydotci.Web/Deydotci.Web.csproj -c Release -o /app && rm -f /app/*.dbg

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app

FROM runtime AS identity
COPY --from=build-identity /app .
ENTRYPOINT ["dotnet", "Deydotci.Identity.dll"]

FROM runtime AS platform
COPY --from=build-platform /app .
ENTRYPOINT ["dotnet", "Deydotci.Platform.dll"]

FROM mcr.microsoft.com/dotnet/runtime-deps:11.0 AS web
WORKDIR /app
COPY --from=build-web /app .
# Mount storage here that outlives the container. A new volume takes its owner from this folder.
RUN mkdir /session-keys && chown app:app /session-keys
ENV SessionKeys__Folder=/session-keys
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["./Deydotci.Web"]
