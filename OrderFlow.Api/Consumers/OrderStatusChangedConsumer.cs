using MassTransit;
using Microsoft.AspNetCore.SignalR;
using OrderFlow.Api.Hubs;
using OrderFlow.Application.Orders;

namespace OrderFlow.Api.Consumers;

internal sealed class OrderStatusChangedConsumer(
	IHubContext<OrderHub> hubContext,
	ILogger<OrderStatusChangedConsumer> logger) : IConsumer<OrderStatusChangedEvent>
{
	public async Task Consume(ConsumeContext<OrderStatusChangedEvent> context)
	{
		var message = context.Message;
		logger.LogInformation(
			"[API] Received status update for Order {OrderId}: {Status}. Pushing via SignalR...",
			message.OrderId,
			message.NewStatus);

		var payload = new
		{
			OrderId = message.OrderId,
			Status = message.NewStatus,
			FailureReason = message.FailureReason,
			UpdatedAtUtc = message.UpdatedAtUtc
		};

		await hubContext.Clients.All.SendAsync(
			"OrderStatusUpdated",
			payload,
			context.CancellationToken);
	}
}
