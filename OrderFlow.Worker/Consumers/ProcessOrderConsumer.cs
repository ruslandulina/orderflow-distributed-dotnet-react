using MassTransit;
using Microsoft.EntityFrameworkCore;
using OrderFlow.Application.Abstractions;
using OrderFlow.Application.Orders;
using OrderFlow.Domain.Entities;
using OrderFlow.Worker.Messages;

namespace OrderFlow.Worker.Consumers;

internal sealed class ProcessOrderConsumer(
	IApplicationDbContext dbContext,
	ILogger<ProcessOrderConsumer> logger) : IConsumer<ProcessOrder>
{
	public async Task Consume(ConsumeContext<ProcessOrder> context)
	{
		var order = await dbContext.Orders
			.FirstOrDefaultAsync(o => o.Id == context.Message.OrderId, context.CancellationToken);

		if (order is null)
		{
			logger.LogWarning("[Worker] Order {OrderId} not found in database", context.Message.OrderId);
			return;
		}

		if (order.Status != OrderStatus.Processing)
		{
			logger.LogInformation("[Worker] Order {OrderId} is {Status}; skipping processing", order.Id, order.Status);
			return;
		}

		await Task.Delay(TimeSpan.FromSeconds(3), context.CancellationToken);

		if (order.TotalAmount > 100_000)
		{
			throw new InvalidOperationException("Amount exceeds automatic approval limit.");
		}

		order.MarkAsCompleted();
		await context.Publish(
			new OrderStatusChangedEvent(order.Id, order.Status, null, DateTime.UtcNow),
			context.CancellationToken);
		await dbContext.SaveChangesAsync(context.CancellationToken);
		logger.LogInformation("[Worker] Order {OrderId} successfully completed", order.Id);
	}
}
