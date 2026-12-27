using Microsoft.AspNetCore.SignalR;

namespace OrderFlow.Api.Hubs;

public sealed class OrderHub : Hub
{
	// Allows React clients to subscribe to updates for a specific order
	public async Task SubscribeToOrder(string orderId)
	{
		await Groups.AddToGroupAsync(Context.ConnectionId, $"order-{orderId}");
	}
}
