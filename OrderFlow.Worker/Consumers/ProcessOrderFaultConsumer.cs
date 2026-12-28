using MassTransit;
using Microsoft.EntityFrameworkCore;
using OrderFlow.Application.Abstractions;
using OrderFlow.Application.Orders;
using OrderFlow.Domain.Entities;
using OrderFlow.Worker.Messages;

namespace OrderFlow.Worker.Consumers;

internal sealed class ProcessOrderFaultConsumer(
	IApplicationDbContext dbContext,
	ILogger<ProcessOrderFaultConsumer> logger) : IConsumer<Fault<ProcessOrder>>
{
	public async Task Consume(ConsumeContext<Fault<ProcessOrder>> context)
	{
		var order = await dbContext.Orders
			.FirstOrDefaultAsync(o => o.Id == context.Message.Message.OrderId, context.CancellationToken);

		if (order is null)
		{
			logger.LogWarning("[Worker] Order {OrderId} not found for processing fault", context.Message.Message.OrderId);
			return;
		}

		if (order.Status != OrderStatus.Processing)
		{
			logger.LogInformation("[Worker] Order {OrderId} is {Status}; skipping processing fault", order.Id, order.Status);
			return;
		}

		var reason = context.Message.Exceptions.FirstOrDefault()?.Message ?? "Order processing failed.";
		if (reason.Length > 1000)
		{
			reason = reason[..1000];
		}

		order.MarkAsFailed(reason);
		await context.Publish(
			new OrderStatusChangedEvent(order.Id, order.Status, reason, DateTime.UtcNow),
			context.CancellationToken);
		await dbContext.SaveChangesAsync(context.CancellationToken);
		logger.LogError("[Worker] Order {OrderId} failed after retries: {Reason}", order.Id, reason);
	}
}
