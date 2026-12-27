namespace OrderFlow.Application.Orders
{
	// Event that is published in RabbitMQ when a new order is created
	public record OrderCreatedEvent(
		Guid OrderId,
		string CustomerName,
		decimal TotalAmount,
		DateTime CreatedAtUtc
	);
}
