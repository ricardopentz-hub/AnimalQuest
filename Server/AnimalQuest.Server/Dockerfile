FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY AnimalQuest.Server.csproj ./
RUN dotnet restore AnimalQuest.Server.csproj
COPY . ./
RUN dotnet publish AnimalQuest.Server.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:5000
EXPOSE 5000
COPY --from=build /app ./
ENTRYPOINT ["dotnet", "AnimalQuest.Server.dll"]
