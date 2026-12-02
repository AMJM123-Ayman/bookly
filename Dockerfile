# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY Directory.Build.props .editorconfig Bookly.slnx ./
COPY src/Bookly.Domain/Bookly.Domain.csproj src/Bookly.Domain/
COPY src/Bookly.Infrastructure/Bookly.Infrastructure.csproj src/Bookly.Infrastructure/
COPY src/Bookly.Web/Bookly.Web.csproj src/Bookly.Web/
RUN dotnet restore src/Bookly.Web/Bookly.Web.csproj
COPY src/ src/
RUN dotnet publish src/Bookly.Web/Bookly.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir /data && chown app /data
USER app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ConnectionStrings__Default="Data Source=/data/bookly.db"
VOLUME /data
EXPOSE 8080
ENTRYPOINT ["dotnet", "Bookly.Web.dll"]
