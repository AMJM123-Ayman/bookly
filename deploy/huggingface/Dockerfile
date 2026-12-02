# Hugging Face Space for the live demo. The Space holds only this file and its README;
# the app itself is cloned from GitHub at build time, so every push to main can be redeployed with "Factory rebuild".
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
RUN git clone --depth 1 https://github.com/AMJM123-Ayman/bookly.git /src
WORKDIR /src
RUN dotnet publish src/Bookly.Web/Bookly.Web.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
# Spaces run the container as user 1000 and route traffic to port 7860.
USER 1000
ENV ASPNETCORE_HTTP_PORTS=7860 \
    ConnectionStrings__Default="Data Source=/tmp/bookly.db" \
    Demo__Enabled=true \
    Email__PublicUrl=https://amjm123-ayman-bookly.hf.space
EXPOSE 7860
ENTRYPOINT ["dotnet", "Bookly.Web.dll"]
