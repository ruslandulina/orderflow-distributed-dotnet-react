using MassTransit;
using Microsoft.EntityFrameworkCore;
using OrderFlow.Application.Abstractions;
using OrderFlow.Domain.Entities;

namespace OrderFlow.Application.Orders;

internal sealed class OrderService(
	IApplicationDbContext dbContext,
	IPublishEndpoint publishEndpoint) : IOrderService
{
	public async Task<(OrderResponse Order, bool IsCreated)> CreateOrderAsync(
		CreateOrderRequest request,
		string idempotencyKey,
		CancellationToken cancellationToken = default)
	{
		// 1. Check if an order with the same idempotency key already exists in the database. Doble clicks and retries will not create duplicates.
		var existingOrder = await dbContext.Orders
			.AsNoTracking()
			.FirstOrDefaultAsync(o => o.IdempotencyKey == idempotencyKey, cancellationToken);

		if (existingOrder is not null)
		{
			return (MapToResponse(existingOrder), IsCreated: false);
		}

		// 2. Create domain entity and add it to the DbContext. It will be saved in the database in the next step.
		var order = Order.Create(request.CustomerName, request.TotalAmount, idempotencyKey);
		dbContext.Orders.Add(order);

		// 3. Publish event to the broker (will be intercepted via Outbox in Infrastructure!)
		await publishEndpoint.Publish(
			new OrderCreatedEvent(order.Id, order.CustomerName, order.TotalAmount, order.CreatedAtUtc),
			cancellationToken);

		// 4. Atomically save the order and Outbox message in a single SQL Server transaction
		await dbContext.SaveChangesAsync(cancellationToken);

		return (MapToResponse(order), IsCreated: true);
	}

	public async Task<OrderResponse?> GetOrderByIdAsync(Guid id, CancellationToken cancellationToken = default)
	{
		var order = await dbContext.Orders
			.AsNoTracking()
			.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

		return order is null ? null : MapToResponse(order);
	}

	public async Task<PagedOrdersResponse> GetOrdersAsync(
		Guid? cursor,
		int pageSize,
		string? search,
		CancellationToken cancellationToken = default)
	{
		pageSize = Math.Clamp(pageSize, 1, 100);

		// AsNoTracking disables EF Core change tracking for better performance when we only read data and don't modify it.
		var query = dbContext.Orders.AsNoTracking();

		if (!string.IsNullOrWhiteSpace(search))
		{
			query = query.Where(o => o.CustomerName.Contains(search));
		}

		// Keyset (Cursor) pagination: instead of slow OFFSET, take records less than the last Id
		if (cursor.HasValue)
		{
			query = query.Where(o => o.Id < cursor.Value);
		}

		// Request one more item than pageSize (pageSize + 1) to determine if there is a next page
		var items = await query
			.OrderByDescending(o => o.Id)
			.Take(pageSize + 1)
			.Select(o => new OrderResponse(
				o.Id,
				o.CustomerName,
				o.TotalAmount,
				o.Status,
				o.CreatedAtUtc,
				o.ProcessedAtUtc,
				o.FailureReason))
			.ToListAsync(cancellationToken);

		var hasMore = items.Count > pageSize;
		if (hasMore)
		{
			items.RemoveAt(items.Count - 1);
		}

		var nextCursor = hasMore ? items[^1].Id : (Guid?)null;

		return new PagedOrdersResponse(items, nextCursor, hasMore);
	}

	private static OrderResponse MapToResponse(Order order) => new(
		order.Id,
		order.CustomerName,
		order.TotalAmount,
		order.Status,
		order.CreatedAtUtc,
		order.ProcessedAtUtc,
		order.FailureReason);
}
