# Stage 1: Generate self-contained migration bundle
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

RUN dotnet tool install --global dotnet-ef --version 10.0.16
ENV PATH="$PATH:/root/.dotnet/tools"

COPY ["OrderFlow.Api/OrderFlow.Api.csproj", "OrderFlow.Api/"]
COPY ["OrderFlow.Application/OrderFlow.Application.csproj", "OrderFlow.Application/"]
COPY ["OrderFlow.Domain/OrderFlow.Domain.csproj", "OrderFlow.Domain/"]
COPY ["OrderFlow.Infrastructure/OrderFlow.Infrastructure.csproj", "OrderFlow.Infrastructure/"]

RUN dotnet restore "OrderFlow.Infrastructure/OrderFlow.Infrastructure.csproj"
RUN dotnet restore "OrderFlow.Api/OrderFlow.Api.csproj"

COPY . .
RUN dotnet ef migrations bundle \
    --project OrderFlow.Infrastructure \
    --startup-project OrderFlow.Api \
    --self-contained \
    -r linux-x64 \
    -o /app/efbundle

# Stage 2: Minimal runtime image containing ONLY the efbundle binary
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/efbundle .

USER $APP_UID
ENTRYPOINT ["/bin/sh", "-c", "./efbundle --connection \"$ConnectionStrings__DefaultConnection\""]
