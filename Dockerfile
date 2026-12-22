FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY global.json NuGet.Config Directory.Build.props Deydotci.slnx ./
COPY src/Deydotci.Contracts/Deydotci.Contracts.csproj src/Deydotci.Contracts/
COPY src/Deydotci.Web/Deydotci.Web.csproj src/Deydotci.Web/
COPY src/Deydotci.Platform/Deydotci.Platform.csproj src/Deydotci.Platform/
RUN dotnet restore src/Deydotci.Platform/Deydotci.Platform.csproj
COPY src/ src/
RUN dotnet publish src/Deydotci.Platform/Deydotci.Platform.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "Deydotci.Platform.dll"]
