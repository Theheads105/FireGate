# Multi-stage Dockerfile for Glama MCP introspection and containerized usage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/FireGate/FireGate.csproj src/FireGate/
COPY assets/ assets/
COPY src/FireGate/ src/FireGate/

RUN dotnet publish src/FireGate/FireGate.csproj \
    -c Release \
    -p:PublishSingleFile=false \
    --self-contained false \
    -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
ENV FIREGATE_DATA_DIR=/tmp/firegate-data
COPY --from=build /app .

ENTRYPOINT ["dotnet", "/app/FireGate.dll", "mcp"]
