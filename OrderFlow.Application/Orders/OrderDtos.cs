using OrderFlow.Domain.Entities;

namespace OrderFlow.Application.Orders;

// DTOs (Data Transfer Objects) input request to create an order
public record CreateOrderRequest(
	string CustomerName,
	decimal TotalAmount
);

// DTOs (Data Transfer Objects) output response for order details
public record OrderResponse(
	Guid Id,
	string CustomerName,
	decimal TotalAmount,
	OrderStatus Status,
	DateTime CreatedAtUtc,
	DateTime? ProcessedAtUtc,
	string? FailureReason
);

// DTOs (Data Transfer Objects) model for Keyset (Cursor) pagination — works in O(1) on millions of rows in MS SQL
public record PagedOrdersResponse(
	IReadOnlyList<OrderResponse> Items,
	Guid? NextCursor, // Id of the last item for the next request
	bool HasMore
);
