using MassTransit;
using Microsoft.EntityFrameworkCore;
using OrderFlow.Application.Abstractions;
using OrderFlow.Application.Orders;

namespace OrderFlow.Worker.Consumers;

internal sealed class OrderCreatedConsumer(
	IApplicationDbContext dbContext,
	IPublishEndpoint publishEndpoint,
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

		// Transition to Processing and publish status change event to RabbitMQ
		order.MarkAsProcessing();
		await publishEndpoint.Publish(
			new OrderStatusChangedEvent(order.Id, order.Status, null, DateTime.UtcNow),
			context.CancellationToken);
		await dbContext.SaveChangesAsync(context.CancellationToken);

		try
		{
			// Simulate heavy background processing (3 seconds)
			await Task.Delay(TimeSpan.FromSeconds(3), context.CancellationToken);

			// Simulate business failure to demonstrate Retry & Dead Letter Queue
			if (message.TotalAmount > 100_000)
			{
				throw new InvalidOperationException("Amount exceeds automatic approval limit.");
			}

			order.MarkAsCompleted();
			await publishEndpoint.Publish(
				new OrderStatusChangedEvent(order.Id, order.Status, null, DateTime.UtcNow),
				context.CancellationToken);
			await dbContext.SaveChangesAsync(context.CancellationToken);

			logger.LogInformation("[Worker] Order {OrderId} successfully completed", message.OrderId);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "[Worker] Failed to process Order {OrderId}", message.OrderId);

			order.MarkAsFailed(ex.Message);
			await publishEndpoint.Publish(
				new OrderStatusChangedEvent(order.Id, order.Status, ex.Message, DateTime.UtcNow),
				context.CancellationToken);
			await dbContext.SaveChangesAsync(context.CancellationToken);

			// Rethrow to trigger MassTransit retry policy and eventual DLQ routing
			throw;
		}
	}
}
