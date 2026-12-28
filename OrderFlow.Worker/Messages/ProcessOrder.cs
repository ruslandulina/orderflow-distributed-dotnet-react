namespace OrderFlow.Worker.Messages;

public record ProcessOrder(Guid OrderId)
{
	public const string QueueName = "process-order";
	public const string FaultQueueName = "process-order-fault";
}
