import { CreateOrderForm } from './features/create-order/createOrderForm';
import { OrdersList } from './features/orders-list/ordersList';
import './App.css';

export default function App() {
  return (
    <div className="app">
      <h1>OrderFlow — Full-Stack Event-Driven Prototype</h1>
      <p className="app-description">
        React + Redux Toolkit + TanStack Query + SignalR → .NET Core + EF Core (SQL Server) + MassTransit (RabbitMQ)
      </p>

      <CreateOrderForm />
      <OrdersList />
    </div>
  );
}
