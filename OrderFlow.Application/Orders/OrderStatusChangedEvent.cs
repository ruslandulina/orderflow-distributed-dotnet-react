using OrderFlow.Domain.Entities;

namespace OrderFlow.Application.Orders;

// Integration event published by Worker and consumed by API to push SignalR updates
public record OrderStatusChangedEvent(
	Guid OrderId,
	OrderStatus NewStatus,
	string? FailureReason,
	DateTime UpdatedAtUtc
);
