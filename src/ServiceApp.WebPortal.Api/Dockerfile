FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["src/ServiceApp.WebPortal.Api/ServiceApp.WebPortal.Api.csproj", "src/ServiceApp.WebPortal.Api/"]
RUN dotnet restore "src/ServiceApp.WebPortal.Api/ServiceApp.WebPortal.Api.csproj"
COPY . .
WORKDIR "/src/src/ServiceApp.WebPortal.Api"
RUN dotnet publish "ServiceApp.WebPortal.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ServiceApp.WebPortal.Api.dll"]
