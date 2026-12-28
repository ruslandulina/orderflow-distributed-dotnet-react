using MassTransit;
using Microsoft.EntityFrameworkCore;
using OrderFlow.Application.Abstractions;
using OrderFlow.Application.Orders;
using OrderFlow.Domain.Entities;
using OrderFlow.Worker.Messages;

namespace OrderFlow.Worker.Consumers;

internal sealed class OrderCreatedConsumer(
	IApplicationDbContext dbContext,
	ILogger<OrderCreatedConsumer> logger) : IConsumer<OrderCreatedEvent>
{
	public async Task Consume(ConsumeContext<OrderCreatedEvent> context)
	{
		var message = context.Message;
		logger.LogInformation("[Worker] Processing Order {OrderId} for {Customer}", message.OrderId, message.CustomerName);

		var order = await dbContext.Orders
			.FirstOrDefaultAsync(o => o.Id == message.OrderId, context.CancellationToken);

		if (order is null)
		{
			logger.LogWarning("[Worker] Order {OrderId} not found in database", message.OrderId);
			return;
		}

		if (order.Status is OrderStatus.Completed or OrderStatus.Failed)
		{
			logger.LogInformation("[Worker] Order {OrderId} is already {Status}; skipping creation event", order.Id, order.Status);
			return;
		}

		if (order.Status == OrderStatus.Pending)
		{
			order.MarkAsProcessing();
			await context.Publish(
				new OrderStatusChangedEvent(order.Id, order.Status, null, DateTime.UtcNow),
				context.CancellationToken);
		}

		// A stable message ID deduplicates rescheduled processing within the inbox window.
		var endpoint = await context.GetSendEndpoint(new Uri($"queue:{ProcessOrder.QueueName}"));
		await endpoint.Send(new ProcessOrder(order.Id), send =>
		{
			send.MessageId = order.Id;
			send.FaultAddress = new Uri($"queue:{ProcessOrder.FaultQueueName}");
		}, context.CancellationToken);
		await dbContext.SaveChangesAsync(context.CancellationToken);
	}
}
