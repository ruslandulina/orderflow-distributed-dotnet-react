import * as signalR from '@microsoft/signalr';
import { QueryClient } from '@tanstack/react-query';
import type { OrderStatus } from './generated/types.gen';

interface OrderStatusUpdatedPayload {
  orderId: string;
  status: OrderStatus;
  failureReason?: string | null;
  updatedAtUtc: string;
}

class OrderSignalRService {
  private connection: signalR.HubConnection | null = null;
  private retryTimer: ReturnType<typeof setTimeout> | null = null;

  public start(queryClient: QueryClient): void {
    if (this.connection) {
      return;
    }

    const baseUrl = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5054';

    const connection = new signalR.HubConnectionBuilder()
      .withUrl(`${baseUrl}/hubs/orders`)
      // Automatic reconnect with exponential backoff if backend restarts
      .withAutomaticReconnect([0, 2000, 5000, 10000])
      .configureLogging(signalR.LogLevel.Warning)
      .build();
    this.connection = connection;

    // Listen to server push events from RabbitMQ worker
    connection.on('OrderStatusUpdated', (payload: OrderStatusUpdatedPayload) => {
      console.info('[SignalR] Order status updated:', payload);
      this.invalidateOrders(queryClient);
    });

    connection.onreconnected(() => {
      void queryClient.invalidateQueries();
    });

    connection.onclose((error) => {
      if (this.connection === connection) {
        console.warn('[SignalR] Connection closed; retrying.', error);
        this.scheduleRetry(connection, queryClient);
      }
    });

    void this.connect(connection, queryClient);
  }

  private async connect(connection: signalR.HubConnection, queryClient: QueryClient): Promise<void> {
    try {
      await connection.start();
      if (this.connection === connection) {
        console.info('[SignalR] Connected to OrderHub');
        this.invalidateOrders(queryClient);
      }
    } catch (error) {
      if (this.connection === connection) {
        console.error('[SignalR] Connection error; retrying.', error);
        this.scheduleRetry(connection, queryClient);
      }
    }
  }

  private scheduleRetry(connection: signalR.HubConnection, queryClient: QueryClient): void {
    if (this.retryTimer !== null) {
      return;
    }

    this.retryTimer = setTimeout(() => {
      this.retryTimer = null;
      if (this.connection === connection) {
        void this.connect(connection, queryClient);
      }
    }, 5000);
  }

  private invalidateOrders(queryClient: QueryClient): void {
    void queryClient.invalidateQueries({
      predicate: (query) =>
        Array.isArray(query.queryKey) &&
        typeof query.queryKey[0] === 'object' &&
        query.queryKey[0] !== null &&
        '_id' in query.queryKey[0] &&
        String(query.queryKey[0]._id).includes('getApiV1Orders'),
    });
  }

  public async stop(): Promise<void> {
    const connection = this.connection;
    this.connection = null;
    if (this.retryTimer !== null) {
      clearTimeout(this.retryTimer);
      this.retryTimer = null;
    }
    if (!connection) {
      return;
    }

    await connection.stop();
  }
}

// Singleton instance decoupled from React component lifecycle
export const orderSignalRService = new OrderSignalRService();
