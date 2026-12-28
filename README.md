# OrderFlow

An event-driven order-processing pet project built with .NET 10, React, SQL Server, RabbitMQ, and SignalR, deployed to Azure Kubernetes Service through GitHub Actions.

> [!NOTE]
> **This is a pet project for learning and experimentation, not a production-ready order platform.**

The API accepts an order quickly, a separate Worker processes it asynchronously, and the dashboard refreshes its data when it receives a status notification. The project demonstrates application layering, a transactional bus outbox, background consumers, retries, cursor pagination, real-time notifications, containerization, and Azure OIDC-based delivery.

Commit and branch conventions are documented in [CONTRIBUTING.md](CONTRIBUTING.md).

> **Scope:** This document describes the current source, not an idealized production architecture. Azure infrastructure was checked against the running AKS cluster on **2026-12-28**; later source changes are not necessarily deployed there. Optional features and implementation gaps are identified explicitly.

> [!IMPORTANT]
> **Implemented:** MassTransit consumer inbox/outbox coordinates each Worker's SQL changes and outgoing messages. Completed and Failed orders are not restarted by a repeated creation event. SignalR reconnects invalidate the query cache.

> [!WARNING]
> **Remaining limitations:**
> - **SignalR:** Notifications are not replayed; reconnecting refreshes cached queries instead.
> - **AKS:** SQL Server and RabbitMQ have no configured persistent volumes. The public ingress has no TLS, and the application has no user authentication.
>
> See [messaging and consistency](#messaging-consistency-and-failure-handling) and the [full limitations list](#current-limitations-and-next-steps).

## Contents

- [Architecture at a glance](#architecture-at-a-glance)
- [Technology stack](#technology-stack)
- [Solution structure and dependencies](#solution-structure-and-dependencies)
- [Order lifecycle](#order-lifecycle)
- [Messaging, consistency, and failure handling](#messaging-consistency-and-failure-handling)
- [Frontend architecture](#frontend-architecture)
- [Persistence model](#persistence-model)
- [HTTP and SignalR contracts](#http-and-signalr-contracts)
- [Azure infrastructure](#azure-infrastructure)
- [Secrets and identities](#secrets-and-identities)
- [Build and deployment pipeline](#build-and-deployment-pipeline)
- [Running locally](#running-locally)
- [Database migrations](#database-migrations)
- [Checks and tests](#checks-and-tests)
- [Operations and troubleshooting](#operations-and-troubleshooting)
- [Current limitations and next steps](#current-limitations-and-next-steps)

## Architecture at a glance

There are **four application images**:

| Image | Responsibility | Lifetime |
|---|---|---|
| `orderflow-client` | Nginx serves the compiled React application | Long-running |
| `orderflow-api` | HTTP endpoints, SignalR hub, and status-event consumer | Long-running |
| `orderflow-worker` | Starts and processes orders and handles processing faults | Long-running |
| `orderflow-migrator` | Runs the EF Core migration bundle | One-shot container / Kubernetes Job |

SQL Server and RabbitMQ are additional infrastructure containers. In AKS they run inside the cluster, not as Azure SQL Database or Azure Service Bus.

### Application communication

```mermaid
flowchart LR
    Browser["Browser<br/>React dashboard"]

    subgraph APIHost["OrderFlow.Api"]
        Controller["OrdersController"]
        Service["OrderService"]
        Relay["OrderStatusChangedConsumer"]
        Hub["OrderHub / IHubContext"]
        Delivery["MassTransit bus-outbox delivery"]
        Controller --> Service
        Relay --> Hub
    end

    SQL[("SQL Server<br/>Orders + MassTransit tables")]
    Rabbit["RabbitMQ"]
    Worker["OrderFlow.Worker<br/>creation, processing, and fault consumers"]
    Migrator["EF migration bundle"]

    Browser -->|"POST and GET /api/v1/Orders"| Controller
    Service -->|"Read orders / save order + outbox"| SQL
    SQL -->|"Pending outbox messages"| Delivery
    Delivery -->|"OrderCreatedEvent"| Rabbit
    Rabbit -->|"order-created / process-order / process-order-fault queues"| Worker
    Worker -->|"Commit order, inbox, and outgoing messages"| SQL
    Worker -->|"Deliver ProcessOrder and status events via consumer outbox"| Rabbit
    Rabbit -->|"order-status-changed queue"| Relay
    Hub -->|"OrderStatusUpdated via SignalR"| Browser
    Migrator -->|"Apply EF migrations"| SQL
```

Important boundaries:

- The browser talks to the API, never directly to SQL Server or RabbitMQ.
- The API does not wait for the Worker to finish before accepting an order.
- The Worker has no public HTTP endpoint or Kubernetes Service.
- Both backend hosts share the Application, Domain, and Infrastructure projects.
- Both hosts access the **same database**. This is a shared-database distributed prototype, not a database-per-service microservices design.
- SignalR is a notification channel. The UI retrieves authoritative order data through HTTP after a notification.
- Infrastructure bootstrap and schema migration are separate from normal request processing.

## Technology stack

| Area | Technologies and role |
|---|---|
| Backend | .NET 10, ASP.NET Core controllers, .NET Worker Service |
| Domain | C# order entity, numeric order-status enum, application-generated UUIDv7 identifiers |
| Persistence | EF Core 10, SQL Server 2022, code-first migrations |
| Messaging | MassTransit 8.5, RabbitMQ 3 management image, EF bus and consumer outboxes |
| Real time | ASP.NET Core SignalR; optional Azure SignalR Service integration |
| Frontend | React 19, TypeScript, Vite 8 |
| Server-state management | TanStack Query, generated SDK and query-option helpers |
| UI-state management | Redux Toolkit |
| Forms | React Hook Form and Zod |
| API client generation | `@hey-api/openapi-ts` |
| Containers | Multi-stage Docker builds, Nginx for static assets |
| Local orchestration | Docker Compose |
| Cloud | AKS, ACR, Azure Key Vault, managed identities, Microsoft Entra ID |
| Delivery | GitHub Actions, GitHub OIDC, Azure CLI, kubectl, kubelogin |
| Tests | xUnit for domain and Worker behavior; Node's built-in test runner for SignalR recovery behavior |

Exact dependency versions are recorded in the project files and [client/package.json](client/package.json); the frontend dependency graph is locked by `package-lock.json`.

## Solution structure and dependencies

Open [OrderFlow.slnx](OrderFlow.slnx) for the backend solution.

```text
OrderFlow.Api\
  Controllers\OrdersController.cs
  Consumers\OrderStatusChangedConsumer.cs
  Hubs\OrderHub.cs
  Program.cs
OrderFlow.Application\
  Abstractions\IApplicationDbContext.cs
  Orders\OrderService.cs
  Orders\OrderDtos.cs
  Orders\OrderCreatedEvent.cs
  Orders\OrderStatusChangedEvent.cs
OrderFlow.Domain\
  Entities\Order.cs
  Entities\OrderStatus.cs
OrderFlow.Infrastructure\
  Persistence\ApplicationDbContext.cs
  Persistence\ApplicationDbContextFactory.cs
  Migrations\
  DependencyInjection.cs
OrderFlow.Worker\
  Consumers\OrderCreatedConsumer.cs
  Consumers\ProcessOrderConsumer.cs
  Consumers\ProcessOrderFaultConsumer.cs
  Messages\ProcessOrder.cs
  Program.cs
OrderFlow.Domain.Tests\
OrderFlow.Worker.Tests\
client\
  src\features\create-order\
  src\features\orders-list\
  src\app\store\
  src\shared\api\
  tests\
k8s\
  00-secret-provider.yaml
  01-infra.yaml
  02-migration-job.yaml
  03-apps.yaml
.github\workflows\deploy-aks.yml
docker-compose.yml
migrator.dockerfile
setup-github-oidc.ps1
deploy.ps1
```

Arrows below mean **project references**, not network calls:

```mermaid
flowchart TD
    API["OrderFlow.Api"] --> App["OrderFlow.Application"]
    API --> Infra["OrderFlow.Infrastructure"]
    Worker["OrderFlow.Worker"] --> App
    Worker --> Infra
    Infra --> App
    Infra --> Domain["OrderFlow.Domain"]
    App --> Domain
    Tests["OrderFlow.Domain.Tests"] --> Domain
    WorkerTests["OrderFlow.Worker.Tests"] --> Worker
```

| Project | Owns |
|---|---|
| Domain | Order data, creation rules, and status-changing methods; no external package dependencies |
| Application | Order use cases, request/response records, integration-event records, and database abstraction |
| Infrastructure | EF configuration, migrations, SQL Server registration, MassTransit/RabbitMQ setup |
| API | HTTP and SignalR transport, status-event-to-browser relay |
| Worker | Creation, processing, and fault consumers, simulated work, and retry configuration |

The Application project deliberately references EF Core and MassTransit. Its abstraction exposes `DbSet<Order>` and it publishes through `IPublishEndpoint`; this is pragmatic layering rather than complete persistence/messaging independence.

## Order lifecycle

### Successful order

```mermaid
sequenceDiagram
    actor User
    participant UI as React / TanStack Query
    participant API as OrderFlow.Api
    participant DB as SQL Server
    participant Outbox as Bus-outbox delivery
    participant MQ as RabbitMQ
    participant Worker as OrderFlow.Worker

    User->>UI: Submit customer and amount
    UI->>API: POST /api/v1/Orders + Idempotency-Key
    API->>DB: Look up idempotency key
    alt Key already exists
        DB-->>API: Existing order
        API-->>UI: 200 OK + existing order
    else New order
        Note over API,DB: Publish is captured by the API bus outbox
        API->>DB: Save Pending order and outbox message atomically
        API-->>UI: 202 Accepted + order + Location
        UI->>API: Refetch order list
        Outbox->>DB: Read pending outbox work
        Outbox->>MQ: Deliver OrderCreatedEvent
        MQ->>Worker: Consume OrderCreatedEvent
        Worker->>DB: Commit Processing + status event + ProcessOrder in consumer outbox
        Worker->>MQ: Deliver outbox messages
        MQ->>API: Consume OrderStatusChangedEvent
        API-->>UI: SignalR OrderStatusUpdated
        UI->>API: Refetch orders
        MQ->>Worker: Consume ProcessOrder
        Note over Worker: Simulated processing: 3 seconds
        Worker->>DB: Commit Completed + status event in consumer outbox
        Worker->>MQ: Deliver outbox message
        MQ->>API: Consume OrderStatusChangedEvent
        API-->>UI: SignalR OrderStatusUpdated
        UI->>API: Refetch orders
        API-->>UI: Current persisted order data
    end
```

Each Worker step commits its database update and outbound messages together. Broker delivery follows the database commit. Processing is a separate step, so its status can be observed while work is in progress.

### States and demo business rule

```mermaid
stateDiagram-v2
    [*] --> Pending: Order.Create
    Pending --> Processing: Worker receives event
    Processing --> Completed: Amount at most 100000
    Processing --> Failed: Retries exhausted and fault consumed
```

| Value | Status | Dashboard label | Behavior |
|---|---|---|---|
| `0` | Pending | Pending (In Queue) | Initial persisted state |
| `1` | Processing | Processing... | Worker has started an attempt |
| `2` | Completed | Completed | Successful attempt; `ProcessedAtUtc` is set |
| `3` | Failed | Failed (DLQ) | Processing fault consumed after retries; failure reason and timestamp are stored |

The Worker simulates a three-second operation. An amount **greater than `100000`** throws `InvalidOperationException`; an amount equal to the threshold does not.

The creation consumer skips Completed and Failed orders. For an order already Processing it reschedules work, allowing an event interrupted by an older Worker version to recover. Every `ProcessOrder` message uses the order ID as its message ID, so the processing inbox can deduplicate these rescheduled messages within its detection window. The processing consumer only acts on orders in Processing. The entity methods themselves do not enforce a state machine, so the diagram describes the consumer flow rather than universally enforced transitions.

## Messaging, consistency, and failure handling

### Integration events

Public integration events live in [OrderFlow.Application/Orders](OrderFlow.Application/Orders); the Worker also defines its own processing message.

| Contract | Producer | Consumer | Fields |
|---|---|---|---|
| `OrderCreatedEvent` | API's `OrderService` | Worker's `OrderCreatedConsumer` | `OrderId`, `CustomerName`, `TotalAmount`, `CreatedAtUtc` |
| `ProcessOrder` | Worker's `OrderCreatedConsumer` | Worker's `ProcessOrderConsumer` | `OrderId`; sent directly to `process-order` |
| `OrderStatusChangedEvent` | Worker | API's `OrderStatusChangedConsumer` | `OrderId`, `NewStatus`, `FailureReason`, `UpdatedAtUtc` |
| `Fault<ProcessOrder>` | MassTransit after failed processing | Worker's `ProcessOrderFaultConsumer` | Original message and exception details; sent to `process-order-fault` |

MassTransit uses a kebab-case endpoint formatter and automatically configures consumer endpoints. The receive queue names are `order-created`, `process-order`, `process-order-fault`, and `order-status-changed`.

`ProcessOrder` is sent to a named queue rather than published. Its fault address points to the fault queue. RabbitMQ's `queue:` send topology can create the destination queue and binding even if that consumer has not started yet.

#### Who calls `ProcessOrderConsumer`?

`OrderCreatedConsumer` does not call `ProcessOrderConsumer` directly:

1. [`OrderCreatedConsumer`](OrderFlow.Worker/Consumers/OrderCreatedConsumer.cs) sends a `ProcessOrder` message to `queue:process-order`. Its consumer outbox saves the message alongside the Processing status.
2. After the transaction commits, MassTransit delivers the message to the RabbitMQ `process-order` queue.
3. MassTransit receives the queued message and calls [`ProcessOrderConsumer.Consume`](OrderFlow.Worker/Consumers/ProcessOrderConsumer.cs). The consumer is registered for that queue in [`OrderFlow.Worker/Program.cs`](OrderFlow.Worker/Program.cs).

If processing exhausts its retries, MassTransit sends a fault message to `process-order-fault`, where `ProcessOrderFaultConsumer` records the failure.

### API transactional bus outbox

For order creation, `IPublishEndpoint.Publish` is intercepted by the EF bus outbox. The order and its outbound message are persisted through the same `ApplicationDbContext.SaveChangesAsync` call.

```mermaid
flowchart LR
    Request["Create-order request"] --> Unit["API scoped ApplicationDbContext"]
    Unit --> Tx["One SQL transaction"]
    Tx --> Orders[("Orders")]
    Tx --> Messages[("OutboxMessage / OutboxState")]
    Messages --> Delivery["MassTransit delivery service"]
    Delivery --> Broker["RabbitMQ"]
```

This removes the API's database-write-versus-publish gap: an accepted order does not depend on a successful direct broker publish inside the HTTP request. Broker delivery can happen after the transaction commits.

The inbox and outboxes protect the database and message-processing steps; SignalR delivery is separate from those transactions.

- **SQL dependency:** SQL Server must be available for order creation; the outbox does not remove that dependency.
- **Lost responses:** An API response can be lost after the database commit; the caller must reuse the idempotency key when retrying.
- **Consumer inbox/outbox:** Receive endpoints use the EF consumer outbox. The inbox tracks a message ID per endpoint for a finite duplicate-detection window. `ProcessOrder` uses the order ID as its message ID, and the consumers also check the order's status.
- **Worker consistency:** Each processing stage commits its order change and outgoing messages in the same SQL transaction. Delivery to RabbitMQ occurs after commit and can be retried.
- **Concurrent messages:** Terminal-state checks are not a database concurrency lock. Any future producer of `ProcessOrder` must preserve the stable message ID rather than relying on status checks alone.
- **Published-event topology:** A published RabbitMQ event can be lost if its consumer queue has never been created and bound. Start the consumers or provision their topology before publishing the first events.
- **Browser notifications:** A notification can be missed or delivered more than once. A duplicate causes a cache refresh, not another order processing attempt; on reconnection the browser refreshes its queries.

### Idempotency

The create-order endpoint requires an `Idempotency-Key` header. The API looks up an existing order by that key and returns it with `200 OK`, instead of creating another order.

The database also has a unique index on the key. This prevents duplicate rows under concurrency, but the code does not yet turn a concurrent unique-index violation into a successful replay response.

Keys are currently global, not scoped to a user or tenant. Reusing a key with a different request body returns the original order; there is no request-payload fingerprint check.

### Retries and error queues

Each Worker endpoint has three configured retries at **1, 3, and 5 seconds**, in addition to the initial attempt. Retry middleware is configured before the consumer outbox so failed attempts roll back before retrying.

For an order-processing exception:

1. The failed attempt's database transaction and outgoing messages roll back; the order remains Processing during retries.
2. After retries are exhausted, MassTransit sends `ProcessOrder` to `process-order_error` and sends `Fault<ProcessOrder>` to the configured fault queue.
3. The fault consumer marks the order Failed and commits the failed-status event with that change.

The dashboard label **Failed (DLQ)** is a display label, not a live query of RabbitMQ. Fault handling is asynchronous and can itself fail; inspect its endpoint and error queue if an order remains Processing.

There is no automated replay endpoint or operator dashboard for error-queue messages. If a consumed event references a missing order, the Worker currently logs a warning and returns rather than failing the message.

## Frontend architecture

| Concern | Implementation |
|---|---|
| Order data | TanStack Query infinite-query cache |
| Search field | Redux Toolkit `ordersUi` slice |
| Search debounce | `useDebounce`, 300 ms |
| Form state | React Hook Form |
| Form validation | Zod: customer name 2-200 characters, positive numeric amount |
| Submission key | A ref holds an idempotency key until a successful submission |
| API calls | Generated Fetch SDK and TanStack Query helpers |
| Notifications | Singleton SignalR service, started outside the React render cycle |
| Styling | Shared application styles in `App.css`, global styles in `index.css` |

The Redux slice also defines `selectedOrderId`, but the current dashboard does not render a separate selected-order detail view.

The orders list requests **10 rows per page** and uses `nextCursor` when loading more. Query defaults use a 30-second stale time and one query retry; this is not periodic polling.

### How real-time refresh actually works

```mermaid
flowchart LR
    Event["OrderStatusChangedEvent"] --> Consumer["API status consumer"]
    Consumer --> Hub["IHubContext sends OrderStatusUpdated"]
    Hub --> Listener["Browser SignalR listener"]
    Listener --> Invalidate["Invalidate matching order query keys"]
    Invalidate --> Fetch["TanStack Query refetches active order queries"]
    Fetch --> Render["React renders current server data"]
```

The listener does not directly patch the order's status in the cache. It uses the event as a reason to refetch.

Connection behavior:

- The client connects to `/hubs/orders`.
- SignalR normally negotiates and establishes a WebSocket connection, with transport fallback handled by the library.
- Automatic reconnection delays are `0`, `2000`, `5000`, and `10000` milliseconds.
- Failed initial connections, or connections closed after automatic retries are exhausted, are retried every five seconds.
- Connecting invalidates order queries; reconnecting invalidates all queries to recover changes missed while disconnected.
- Stopping the service cancels its scheduled retry.

`OrderHub.SubscribeToOrder` can add a connection to an order group, but the UI does not call it. The API currently sends status notifications with `Clients.All`, not to those groups.

### API base URL and container behavior

`VITE_API_BASE_URL` is a **build-time public setting**, not a runtime secret:

| Mode | Base URL |
|---|---|
| Local Vite frontend | `http://localhost:5054` unless overridden |
| Docker Compose frontend | Built with `http://localhost:8080` |
| AKS / GitHub Actions image | Built with an empty value, using the browser's current origin |

The `??` fallback in the client preserves an intentionally empty string. That is important in AKS: `/api` and `/hubs` must go through the same ingress as the website.

The frontend Nginx container serves static assets, enables gzip, caches hashed assets for a year, and falls back to `index.html` for SPA navigation. It **does not** proxy API calls; the AKS ingress routes those requests separately.

## Persistence model

`ApplicationDbContext` contains the order set and the MassTransit persistence entities.

### Orders table

| Property | Storage / constraint | Meaning |
|---|---|---|
| `Id` | GUID primary key, generated by the application | UUIDv7 order identifier |
| `CustomerName` | Required string, maximum 200 characters | Display and search value |
| `TotalAmount` | `decimal(18,2)` | Order amount; no separate currency field |
| `Status` | Numeric enum | Pending, Processing, Completed, or Failed |
| `IdempotencyKey` | Required string, maximum 100 characters; unique index | Deduplicates create requests |
| `CreatedAtUtc` | UTC timestamp | Creation time |
| `ProcessedAtUtc` | Nullable UTC timestamp | Set by completed/failed transitions |
| `FailureReason` | Nullable string, maximum 1000 characters | Processing error detail |

There is also a customer-name index. The current substring search uses `Contains`, so that index should not be interpreted as a guarantee of efficient arbitrary substring searching.

### Framework tables and migrations

| Table | Purpose |
|---|---|
| `OutboxMessage` | Persisted outbound message data |
| `OutboxState` | State used to deliver bus-outbox batches |
| `InboxState` | Tracks received message IDs per endpoint for the duplicate-detection window |
| `__EFMigrationsHistory` | EF Core's applied-migration history |

The checked-in migrations include `InitialCreate` and `SyncOutboxModel`. The second migration aligns the MassTransit outbox schema and indexes.

### Pagination

The API uses `WHERE Id < cursor`, orders by descending `Id`, and fetches `pageSize + 1` rows to determine `hasMore`. Page size defaults to 20 and is clamped to 1-100; the frontend requests 10.

This avoids OFFSET-based pagination, but it is ordered by the database's GUID comparison, **not explicitly by `CreatedAtUtc`**. UUIDv7 does not make SQL Server's `uniqueidentifier` ordering a guaranteed chronological feed. A timestamp-plus-ID cursor would be a separate improvement.

## HTTP and SignalR contracts

### HTTP endpoints

| Method | Path | Purpose | Responses |
|---|---|---|---|
| `POST` | `/api/v1/Orders` | Create or replay an order using `Idempotency-Key` | `202` for new order; `200` for existing key; model-binding/required-header errors can return `400` |
| `GET` | `/api/v1/Orders` | List orders; query parameters `cursor`, `pageSize`, `search` | `200` with `items`, `nextCursor`, `hasMore` |
| `GET` | `/api/v1/Orders/{id}` | Retrieve a single order | `200` or `404` ProblemDetails |
| `GET` | `/health` | Basic ASP.NET Core health endpoint | Healthy/unhealthy result from registered checks |

Example request:

```http
POST /api/v1/Orders
Content-Type: application/json
Idempotency-Key: example-order-attempt-001

{
  "customerName": "Acme",
  "totalAmount": 1250.50
}
```

An order response contains `id`, `customerName`, `totalAmount`, numeric `status`, `createdAtUtc`, `processedAtUtc`, and `failureReason`. A new-order response also has a `Location` header pointing to its GET endpoint.

An accepted response means the order was saved for processing, **not** that processing succeeded.

### SignalR

| Item | Value |
|---|---|
| Mapped hub | `/hubs/orders` |
| Negotiation endpoint | `POST /hubs/orders/negotiate` |
| Server-to-client event | `OrderStatusUpdated` |
| Payload | `orderId`, `status`, `failureReason`, `updatedAtUtc` |
| Available client-to-server method | `SubscribeToOrder(string orderId)` |
| Current notification audience | All connected clients |

`AddSignalR()` registers services. `MapHub<OrderHub>("/hubs/orders")` exposes the network endpoint. `IHubContext<OrderHub>` lets the RabbitMQ consumer send notifications without handling a hub invocation.

### Validation and API documentation caveats

Domain creation rejects blank customer names, nonpositive amounts, and blank idempotency keys. However, the request record does not mirror all database/domain constraints with API validation attributes. Domain exceptions are not currently mapped to a dedicated `400` response.

The API has ProblemDetails exception/status middleware, but that is not a complete business-error mapping layer.

The Development branch maps OpenAPI and Scalar, and the generator expects `/openapi/v1.json`. **The current `Program.cs` does not register `AddOpenApi()`**, so restore that registration before relying on Development startup, Scalar, or API generation. The Production path used in AKS does not map those documentation endpoints.

## Azure infrastructure

### Infrastructure topology

This diagram is deliberately separate from the application-flow diagram. It shows where components run and how deployment identities and secrets connect to them.

```mermaid
flowchart TB
    Browser["Public browser"]
    Runner["GitHub-hosted Ubuntu runner<br/>outside the AKS cluster"]
    Entra["Microsoft Entra ID<br/>GitHub deployment app / service principal"]

    subgraph Azure["Azure subscription"]
        subgraph RG["Application resource group: rg-orderflow"]
            ACR["Azure Container Registry<br/>orderflowacr2026"]
            KV["Azure Key Vault<br/>kv-orderflow-2026"]

            subgraph AKS["AKS: aks-orderflow"]
                ControlPlane["Managed Kubernetes API"]
                Ingress["App Routing NGINX controller<br/>webapprouting.kubernetes.azure.com"]
                ClientSvc["orderflow-client-service<br/>80 to 80"]
                ApiSvc["orderflow-api-service<br/>80 to 8080"]
                ClientPod["React / Nginx Deployment<br/>orderflow-client"]
                ApiPod["API Deployment<br/>orderflow-api"]
                WorkerPod["Worker Deployment<br/>orderflow-worker"]
                SqlSvc["sqlserver-service:1433"]
                RabbitSvc["rabbitmq-service<br/>5672 / 15672"]
                SqlPod[("SQL Server Deployment<br/>no PVC configured")]
                RabbitPod["RabbitMQ Deployment<br/>no PVC configured"]
                Migration["One-shot migration Job"]
                CSI["Secrets Store CSI driver<br/>Azure provider managed identity"]
                Secret["Kubernetes Secret<br/>orderflow-secrets"]
                Config["ConfigMap<br/>orderflow-config"]

                Ingress -->|"/"| ClientSvc
                Ingress -->|"/api and /hubs"| ApiSvc
                ClientSvc --> ClientPod
                ApiSvc --> ApiPod
                ApiPod --> SqlSvc
                WorkerPod --> SqlSvc
                Migration --> SqlSvc
                SqlSvc --> SqlPod
                ApiPod <--> RabbitSvc
                WorkerPod <--> RabbitSvc
                RabbitSvc --> RabbitPod
                CSI -->|"Sync configured keys"| Secret
                Secret -->|"Environment variables"| ApiPod
                Secret -->|"Environment variables"| WorkerPod
                Secret -->|"SQL connection"| Migration
                Secret -->|"SQL password"| SqlPod
                Config --> ApiPod
                Config --> WorkerPod
            end
        end

        subgraph ManagedRG["AKS-managed node resources"]
            LB["Azure public Load Balancer"]
            Node["Single Linux node<br/>standard_b2s_v2"]
        end

        ACR -.->|"Image pulls using kubelet identity"| Node
        Node -.->|"Hosts cluster workloads"| ApiPod
        Node -.->|"Hosts cluster workloads"| WorkerPod
        Node -.->|"Hosts cluster workloads"| ClientPod
        CSI -->|"Read secrets using managed identity"| KV
        LB --> Ingress
    end

    Browser -->|"HTTP port 80"| LB
    Runner -->|"GitHub OIDC assertion"| Entra
    Entra -.->|"Azure access token"| Runner
    Runner -->|"Docker push"| ACR
    Runner -->|"Create Job and update images"| ControlPlane
```

Solid arrows show traffic, configuration, or control operations; dashed arrows describe identity/hosting relationships. The AKS-managed node resource group is separate from the application's resource group; its generated resource names are not hard-coded here.

### Verified deployment snapshot

The following was observed on 2026-12-28, rather than inferred solely from bootstrap scripts:

- One AKS node in `swedencentral`, size `standard_b2s_v2`, Kubernetes `v1.36.6`.
- Ready Deployments: `orderflow-api`, `orderflow-worker`, `orderflow-client`, `sqlserver`, and `rabbitmq`, each at one replica.
- Application images tagged with commit `4c82707dad67ed391284ffa8098b6952bfdb181e`.
- A completed migration Job using the matching migrator image.
- A successful [GitHub Actions deployment run](https://github.com/ruslandulina/orderflow-distributed-dotnet-react/actions/runs/52358847797).
- Ingress class `webapprouting.kubernetes.azure.com`, wildcard host routing, HTTP port 80, and no TLS section.
- No PersistentVolumeClaims in the application namespace.
- The synchronized application Secret contains the four SQL/RabbitMQ keys listed below, not an Azure SignalR connection-string key.

This is a dated snapshot, not an assertion that the cluster is always running or that later deployments have the same versions. In particular, the bootstrap script's resource-group location is not proof of the AKS node region.

### Azure resources and Kubernetes objects

| Resource / object | Role and current configuration |
|---|---|
| `rg-orderflow` | Application resource-group scope used by bootstrap and CI |
| `orderflowacr2026` | ACR registry; bootstrap requests the Basic SKU |
| `aks-orderflow` | AKS cluster; bootstrap requests one node and attaches ACR |
| `kv-orderflow-2026` | Azure Key Vault holding SQL and RabbitMQ secrets |
| App Routing add-on | Provisions the ingress controller and public traffic entry point |
| Secrets Store CSI add-on | Mounts Key Vault material and synchronizes a Kubernetes Secret |
| `orderflow-config` | Production ASP.NET environment, HTTP port 8080, RabbitMQ service host |
| `orderflow-kv-secrets` | `SecretProviderClass` defining Key Vault objects and Secret-key mappings |
| `orderflow-secrets` | Synchronized Kubernetes Secret consumed by application workloads |
| `orderflow-db-migration-*` | Per-workflow-run schema migration Job |

The checked-in Azure setup uses commands rather than Terraform or Bicep. It is not a complete declarative definition of all Azure networking, identities, or account-level policy.

### Kubernetes routing

| Incoming prefix | Kubernetes backend | Container port |
|---|---|---|
| `/api` | `orderflow-api-service:80` | API `8080` |
| `/hubs` | `orderflow-api-service:80` | API `8080` |
| `/` | `orderflow-client-service:80` | Nginx `80` |

The ingress configures 3600-second NGINX proxy read/send timeouts for long-lived connections. There is no host-specific domain, TLS certificate, or HTTP-to-HTTPS configuration in the checked-in Ingress.

SQL Server and RabbitMQ Services are internal ClusterIP Services. RabbitMQ's management port exists inside the cluster, but it is not routed by the public application Ingress.

### Deployment shape and health checks

Every checked-in Deployment has one replica and a `Recreate` strategy. Updating an image can therefore cause downtime; this is not a zero-downtime rolling configuration.

| Workload | CPU request / limit | Memory request / limit |
|---|---|---|
| API | `10m` / `500m` | `128Mi` / `512Mi` |
| Worker | `10m` / `500m` | `128Mi` / `512Mi` |
| Client | `10m` / `200m` | `64Mi` / `128Mi` |
| SQL Server | `10m` / `1000m` | `1Gi` / `2Gi` |
| RabbitMQ | `10m` / `500m` | `128Mi` / `512Mi` |
| Migrator | `25m` / `500m` | `128Mi` / `512Mi` |

Only the API has explicit liveness/readiness probes in these manifests. Both call `/health` on port 8080. There are no registered SQL Server or RabbitMQ dependency health checks, so a healthy response does not prove that order processing works end to end.

### Optional Azure SignalR Service

The API supports Azure SignalR when `Azure:SignalR:ConnectionString` is configured, usually as `Azure__SignalR__ConnectionString` in environment variables.

```mermaid
flowchart LR
    Browser["Browser"] -->|"Negotiate through /hubs/orders"| API["API with AddAzureSignalR"]
    API <-->|"Server connection and hub messages"| ASRS["Azure SignalR Service"]
    Browser <-->|"Persistent client transport"| ASRS
```

Without that setting, browser connections are handled directly by the API's SignalR server. Azure SignalR provisioning and its secret mapping are **not included** in the current infrastructure scripts/manifests; do not assume the managed service is deployed just because the package is referenced.

## Secrets and identities

### Configuration sources

| Execution mode | Secret source |
|---|---|
| Local API / Worker in Development | Per-project .NET User Secrets, or environment variables |
| Docker Compose | Ignored root `.env`, interpolated into container environment variables |
| AKS | Azure Key Vault through Secrets Store CSI and `orderflow-secrets` |
| GitHub Actions Azure login | OIDC federation; no stored Azure client password |

The committed `appsettings.json` files do not contain database or RabbitMQ credentials. User Secrets are outside the repository but are **not encrypted**. Kubernetes Secret encoding is not equivalent to application-level encryption.

### Key Vault mapping

| Key Vault object | Kubernetes Secret key | Consumer |
|---|---|---|
| `SqlConnectionString` | `ConnectionStrings__DefaultConnection` | API, Worker, migration Job |
| `SqlSaPassword` | `MSSQL_SA_PASSWORD` | SQL Server |
| `RabbitMqUser` | `RabbitMq__Username` | API and Worker |
| `RabbitMqPass` | `RabbitMq__Password` | API and Worker |

API, Worker, and SQL Server mount the configured CSI volume at `/mnt/secrets-store`. The application code reads normal configuration/environment variables; it does not parse those mounted files directly. The migration Job consumes the synchronized Kubernetes Secret and does not have its own CSI mount.

The existing setup uses the Azure provider's **VM managed identity** mode (`useVMManagedIdentity: "true"`), with a configured user-assigned identity. This is distinct from GitHub OIDC and is not an AKS Workload Identity configuration.

A CSI Secret sync depends on a workload mounting the SecretProviderClass. Bootstrap must account for that ordering. Secret environment variables in an already running process do not automatically refresh when the backing Secret changes.

### Three different identity responsibilities

| Identity | Responsibility |
|---|---|
| GitHub deployment app / service principal | Federated Azure login, ACR pushes, and deployment operations |
| AKS kubelet identity | Pull application images from ACR after the registry is attached |
| Secrets Store Azure provider managed identity | Read the configured secrets from Key Vault |

Do not grant one identity's permissions as a substitute for configuring the others.

### GitHub OIDC

The workflow expects these repository secrets:

```text
AZURE_CLIENT_ID
AZURE_TENANT_ID
AZURE_SUBSCRIPTION_ID
```

These are identifiers used for OIDC login, not a client-secret/password grant. The workflow requests `id-token: write` only for the deployment job.

Federation uses:

| Field | Value |
|---|---|
| Issuer | `https://token.actions.githubusercontent.com` |
| Audience | `api://AzureADTokenExchange` |
| Branch restriction | `ref:refs/heads/main` |
| Subject prefix | Obtained from the repository's GitHub OIDC configuration |

This repository uses immutable subject claims, so the full subject includes owner and repository IDs:

```text
repo:OWNER@OWNER_ID/REPOSITORY@REPOSITORY_ID:ref:refs/heads/main
```

Use the actual prefix, not a names-only approximation. The setup script obtains it with:

```powershell
gh api repos/ruslandulina/orderflow-distributed-dotnet-react/actions/oidc/customization/sub
```

[setup-github-oidc.ps1](setup-github-oidc.ps1) requires PowerShell 7.3+, Azure CLI authentication, GitHub CLI authentication, and permission to create Entra applications/service principals and Azure role assignments.

```powershell
az login
gh auth login
pwsh -File .\setup-github-oidc.ps1
```

Run this bootstrap only when creating the deployment identity. It creates a new app and service principal; it is **not idempotent** and should not be rerun just to repair a federated subject.

The script grants resource-group `Contributor` and `AcrPush`, and grants namespace `Azure Kubernetes Service RBAC Writer` when Azure RBAC is enabled. Contributor is a broad Azure management-plane role, not Kubernetes data-plane authorization. A tighter production setup should narrow these scopes; a cluster using Kubernetes RBAC may need an administrator-created RoleBinding instead.

## Build and deployment pipeline

Source: [.github/workflows/deploy-aks.yml](.github/workflows/deploy-aks.yml).

Triggers are a push to `main` or manual dispatch. Pushes containing only Markdown (`.md` or `.mdx`), files under `docs/`, or GitHub Actions workflow files are ignored; a push containing any other changed file runs the pipeline. Workflow-only changes can be tested using manual dispatch. Manual dispatch bypasses the path filter, but the deployment job still requires the `main` ref. Runs share a concurrency group with `cancel-in-progress: false`, so a new push does not interrupt an active migration.

```mermaid
flowchart TD
    Trigger["Push to main / manual dispatch"] --> Verify["Build job<br/>.NET restore, Release build, tests<br/>React npm ci, lint, tests, build"]
    Verify --> Login["Deployment job<br/>Azure OIDC login + ACR login"]
    Login --> Build["Docker builds on GitHub Ubuntu runner<br/>migrator, api, worker, client"]
    Build --> Push["Push all images to ACR<br/>tag = github.sha"]
    Push --> Context["Get AKS version<br/>install kubectl and kubelogin<br/>set non-admin AKS context"]
    Context --> Preflight["Check existing Secret and Deployments"]
    Preflight --> Job["Create uniquely named migration Job<br/>using SHA-tagged migrator image"]
    Job --> Wait{"kubectl wait<br/>migration completed?"}
    Wait -->|No| Diagnostics["Describe Job, print logs, fail deployment"]
    Wait -->|Yes| Update["kubectl set image<br/>API, Worker, Client"]
    Update --> Rollout["kubectl rollout status<br/>wait for each Deployment"]
```

### What runs where

Docker builds happen on the **GitHub-hosted runner**, not through Azure ACR Tasks. The pipeline uses `docker build` and `docker push`, not `az acr build`.

This preserves the local-build-and-push workaround used when the Azure trial account would not permit ACR Tasks. `az acr login` only authenticates Docker to the registry.

All four images target `linux/amd64` and are tagged:

```text
orderflowacr2026.azurecr.io/orderflow-migrator:<commit-sha>
orderflowacr2026.azurecr.io/orderflow-api:<commit-sha>
orderflowacr2026.azurecr.io/orderflow-worker:<commit-sha>
orderflowacr2026.azurecr.io/orderflow-client:<commit-sha>
```

The client image is built with an empty `VITE_API_BASE_URL` for same-origin HTTP and SignalR requests. The kubelogin setup step receives GitHub's automatic token to resolve its latest release.

### Migration gate

The workflow reuses [k8s/02-migration-job.yaml](k8s/02-migration-job.yaml) locally, substitutes the migrator image, and creates a Job named:

```text
orderflow-db-migration-<github.run_id>-<github.run_attempt>
```

It does not try to mutate an existing Job's immutable pod template. The Job has:

- `restartPolicy: Never`.
- `backoffLimit: 3`.
- A workflow-added `activeDeadlineSeconds: 600`.
- A `kubectl wait` timeout of 660 seconds.
- `ttlSecondsAfterFinished: 3600` inherited from the manifest.

Failed migration checks prevent the image-update step. Successful migrations are followed by `kubectl set image` and rollout waits, each with a 300-second timeout.

### Deployment prerequisites and boundaries

The workflow assumes that the cluster is running, the runner can reach its Kubernetes API, ACR pulls are authorized, and the infrastructure/Secrets/Deployments already exist. It does not create Azure resources or bootstrap the cluster from an empty subscription.

It also does not reconcile all manifests on every run. Manual `kubectl apply` of the checked-in application manifests can restore their static `v1`/`v3` image tags instead of the SHA deployed by CI.

Migrations run while the old application version can still be active. Schema changes must therefore remain backward-compatible. There is no automatic database rollback, multi-Deployment transaction, or application rollback if a later rollout fails.

## Running locally

### Prerequisites

- Docker with Linux-container support and Docker Compose.
- .NET 10 SDK for running/building the backend outside containers.
- Node.js 22 with npm for frontend development and tests.
- PowerShell 7.3+ for the OIDC bootstrap script.
- Azure CLI, GitHub CLI, and kubectl only when working with Azure/deployments.

The following commands use PowerShell syntax.

> **Development startup caveat:** The current API maps Development-only OpenAPI endpoints without calling `AddOpenApi()`. Correct that registration in `OrderFlow.Api\Program.cs` before using its Development launch profiles or the default Compose API configuration. This README documents the gap rather than silently changing application code.

### Option A: Entire application in Docker Compose

On a fresh clone, create the ignored configuration file:

```powershell
Copy-Item .env.example .env
```

Do not overwrite an existing `.env`. Fill in its three values:

```dotenv
MSSQL_SA_PASSWORD=
RABBITMQ_DEFAULT_USER=
RABBITMQ_DEFAULT_PASS=
```

Use a strong SQL Server password and keep SQL password double quotes out of this Compose configuration, as described in `.env.example`. Real credentials must remain local.

After addressing the Development startup caveat above:

```powershell
docker compose up --build -d
docker compose ps -a
docker compose logs -f api worker migrator
```

Compose starts SQL Server and RabbitMQ, waits for their health checks, runs the migrator, and starts the API/Worker only after successful migration completion. The client depends on the API container starting; it does not have an API-readiness gate.

| Local address | Component |
|---|---|
| `http://localhost:3000` | React application served by Nginx |
| `http://localhost:8080/api/v1/Orders` | API |
| `http://localhost:8080/health` | API health endpoint |
| `http://localhost:8080/hubs/orders` | SignalR hub base URL, not a normal HTML page |
| `localhost:1433` | SQL Server |
| `localhost:5672` | RabbitMQ AMQP |
| `http://localhost:15672` | RabbitMQ management UI |

Compose uses named volumes `sql_data` and `rabbit_data`. These survive an ordinary `docker compose down`; removing volumes destroys their persisted data.

Changing the password in `.env` does not rotate credentials already stored in existing database/broker volumes. Keep application credentials and the actual server credentials synchronized.

### Option B: Infrastructure in Docker, application in development tools

Start only SQL Server and RabbitMQ:

```powershell
docker compose up -d sqlserver rabbitmq
```

Configure both backend projects with User Secrets. Replace the placeholders with local values matching the running containers:

```powershell
foreach ($project in @('OrderFlow.Api', 'OrderFlow.Worker')) {
    dotnet user-secrets set 'ConnectionStrings:DefaultConnection' '<local SQL Server connection string>' --project ".\$project"
    dotnet user-secrets set 'RabbitMq:Username' '<local RabbitMQ username>' --project ".\$project"
    dotnet user-secrets set 'RabbitMq:Password' '<local RabbitMQ password>' --project ".\$project"
}
```

The local SQL hostname is `localhost,1433`, and the local RabbitMQ hostname defaults to `localhost`. The root `.env` is automatically read by Compose, **not** by `dotnet run`.

Apply migrations as described in the next section, then run these in separate terminals:

```powershell
dotnet run --project .\OrderFlow.Api --launch-profile http
```

```powershell
dotnet run --project .\OrderFlow.Worker
```

```powershell
Set-Location .\client
$env:VITE_API_BASE_URL = 'http://localhost:5054'
npm ci
npm run dev
```

The API's HTTP launch profile listens on port 5054. The frontend normally uses Vite port 5173. CORS explicitly allows `http://localhost:5173` and `http://localhost:3000`, with credentials.

### API client generation

The generated files under `client\src\shared\api\generated` are checked in and should not be edited by hand.

Once the API's Development OpenAPI endpoint is available at port 5054:

```powershell
Set-Location .\client
npm run generate:api
```

The generator configuration reads `http://localhost:5054/openapi/v1.json` and emits TypeScript types, a Fetch client, SDK functions, and TanStack Query helpers. Generated sources are excluded from ESLint.

## Database migrations

### Design-time factory

[ApplicationDbContextFactory.cs](OrderFlow.Infrastructure/Persistence/ApplicationDbContextFactory.cs) configures the SQL Server provider without embedding a connection string.

EF tooling uses it instead of starting the API and resolving the runtime service provider. This lets a Docker build generate a migration bundle without SQL/RabbitMQ credentials, an active database, or a running broker.

Normal API and Worker execution still uses the configured DI registration. The design-time factory does not replace their runtime configuration.

Because EF tooling prefers the factory, a local `database update` needs an explicit connection. For example, after securely supplying the connection string in the process environment:

```powershell
dotnet ef database update `
    --project .\OrderFlow.Infrastructure `
    --startup-project .\OrderFlow.Api `
    --connection $env:ConnectionStrings__DefaultConnection
```

The EF CLI version should match the project's EF Core version, currently `10.0.16`.

### Containerized migrator

[migrator.dockerfile](migrator.dockerfile) installs the matching EF CLI and generates a self-contained `linux-x64` bundle. Its final stage contains the bundle rather than the application source/SDK.

At runtime, the entrypoint runs:

```text
./efbundle --connection "$ConnectionStrings__DefaultConnection"
```

Compose and Kubernetes supply that setting at execution time. No production database credentials need to be passed as Docker build arguments.

## Checks and tests

Backend:

```powershell
dotnet restore .\OrderFlow.slnx
dotnet build .\OrderFlow.slnx --configuration Release --no-restore
dotnet test .\OrderFlow.slnx --configuration Release --no-build
```

Frontend:

```powershell
Set-Location .\client
npm ci
npm run lint
npm test
npm run build
```

Current test coverage is intentionally small:

| Test | What it verifies |
|---|---|
| `OrderTests.Create_WithZeroAmount_ThrowsArgumentException` | Domain creation rejects a zero amount |
| `OrderConsumerTests` | Creation schedules processing with a stable message ID, terminal orders are skipped, and faults do not overwrite completed orders |
| `client\tests\order-signalr.test.mjs` | Initial connection retry, cache invalidation, reconnect recovery, and retry cancellation using a mocked SignalR connection |

There is no checked-in SQL Server/RabbitMQ integration-test suite, browser end-to-end suite, or automated concurrent-idempotency test. Passing these tests is not proof of end-to-end distributed correctness.

## Operations and troubleshooting

### Inspect an AKS deployment

These commands assume that kubectl already targets the intended cluster:

```powershell
kubectl get deployments,pods,services,ingresses,jobs --namespace default
kubectl get ingressclass
kubectl logs deployment/orderflow-api --namespace default --tail=100
kubectl logs deployment/orderflow-worker --namespace default --tail=100
kubectl get pvc --namespace default
```

Use `kubectl describe job <job-name>` and `kubectl logs job/<job-name>` for a failed migration. Finished migration Jobs are eligible for deletion after one hour, so inspect their logs promptly.

To access the internal RabbitMQ management UI temporarily:

```powershell
kubectl port-forward service/rabbitmq-service 15672:15672 --namespace default
```

Do not print Secret values into CI logs or commit local diagnostic output containing credentials.

### Common symptoms

| Symptom | Check |
|---|---|
| UI remains Pending until refresh | Browser SignalR connection; `/hubs/orders` mapping/routing; API status consumer; Worker's processing logs |
| Hub negotiation returns 404 | `MapHub<OrderHub>` and ingress `/hubs` path |
| Browser reports CORS errors | Actual frontend origin, allowed origins, and credential support |
| Browser calls localhost from AKS | Client build-time `VITE_API_BASE_URL`; rebuild with an empty value |
| Azure login reports `AADSTS700213` | Exact immutable OIDC subject, issuer, audience, and matching app registration |
| kubelogin cannot resolve its latest release | `GITHUB_TOKEN` environment variable on its setup step |
| Migration Job cannot start | Image-pull access, synchronized Secret existence, SQL reachability, and node resources |
| API/Worker cannot authenticate to RabbitMQ | Broker's actual credentials versus application Secret values |
| Data disappears after pod replacement | AKS SQL/RabbitMQ manifests have no persistent data volumes |
| Local Development API fails around OpenAPI | Missing `AddOpenApi()` registration |

## Current limitations and next steps

This is a learning project, not a production-ready order platform. The most important current boundaries are:

| Area | Current limitation / next step |
|---|---|
| AKS persistence | SQL Server and RabbitMQ have no PVCs. Add persistent storage or managed alternatives before relying on retained orders, outbox records, or queued messages. Compose volumes do not solve AKS persistence. |
| Availability | One node, one replica per workload, and `Recreate` deployments are not highly available. |
| TLS | The checked-in public Ingress has no TLS configuration or domain. HTTPS needs a supported ingress/gateway setup, DNS, and a trusted certificate. |
| Ingress lifecycle | The deployment uses legacy AKS managed NGINX routing. Review Microsoft's [Gateway API migration guidance](https://learn.microsoft.com/en-us/azure/aks/app-routing-gateway-api); the documented managed NGINX support window ended in November 2026. |
| Broker configuration | The Kubernetes RabbitMQ Deployment does not inject `RABBITMQ_DEFAULT_USER/PASS` from the application Secret. Ensure broker-side credentials match the API/Worker credentials; Compose already wires both sides. |
| Broker topology | Published events have no destination until the corresponding consumer queue is created and bound. Provision or start consumers before the first events are published. |
| Authorization | No user authentication/ownership model is implemented. Status broadcasts go to all connected clients. |
| Idempotency | Unique-key races are not mapped to replay responses; no body fingerprint, tenant scope, or expiration policy exists. |
| Consumer consistency | Inbox deduplication is time-limited and keyed by message ID. Future producers of `ProcessOrder` must preserve the stable order-based message ID; terminal-state checks alone are not a concurrency lock. |
| Retry semantics | Permanent business-rule failures are retried like transient failures. The order stays Processing until the asynchronous fault consumer records Failed. |
| Domain transitions | Transitions are unguarded, and failure metadata is not cleared by every later transition. |
| Event/UI timing | Status events are delivered after their Worker transaction commits, but SignalR notifications are not durable and can be missed while a browser is disconnected. |
| Validation | UI, domain, and database constraints are not fully mirrored by API validation/error mapping. |
| Pagination | GUID sorting is not a guarantee of chronological ordering in SQL Server. |
| Health and observability | Basic health endpoint and logs exist; dependency health, metrics, tracing, and alerting are not configured here. |
| Secret rotation | Existing process environment variables and persistent database credentials require explicit rotation/restart procedures. |
| Bootstrap scripts | `deploy.ps1` is a provisioning walkthrough, includes trial-blocked ACR Tasks commands, and ends with an AKS stop command. Review and run selected steps rather than executing it blindly as CI. |
| CI/CD reconciliation | CI changes image references only; it does not manage every Azure/Kubernetes resource or provide automatic application/database rollback. |

For changes to these boundaries, update the corresponding code/manifests and this document together so the diagrams continue to describe the system that actually exists.
