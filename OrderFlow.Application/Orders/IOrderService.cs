namespace OrderFlow.Application.Orders;

public interface IOrderService
{
	Task<(OrderResponse Order, bool IsCreated)> CreateOrderAsync(
		CreateOrderRequest request,
		string idempotencyKey,
		CancellationToken cancellationToken = default);

	Task<OrderResponse?> GetOrderByIdAsync(Guid id, CancellationToken cancellationToken = default);

	Task<PagedOrdersResponse> GetOrdersAsync(
		Guid? cursor,
		int pageSize,
		string? search,
		CancellationToken cancellationToken = default);
}
