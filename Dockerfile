FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ShopDeskDashboard.sln ./
COPY src/ShopDesk.Dashboard/ShopDesk.Dashboard.csproj src/ShopDesk.Dashboard/
RUN dotnet restore src/ShopDesk.Dashboard/ShopDesk.Dashboard.csproj

COPY src/ src/
RUN dotnet publish src/ShopDesk.Dashboard/ShopDesk.Dashboard.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
ENV DOTNET_RUNNING_IN_CONTAINER=true
COPY --from=build /app/publish .
EXPOSE 8080
ENTRYPOINT ["dotnet", "ShopDesk.Dashboard.dll"]
