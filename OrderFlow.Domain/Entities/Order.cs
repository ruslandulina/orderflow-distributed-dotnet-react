namespace OrderFlow.Domain.Entities;

public class Order
{
	public Guid Id { get; private set; }
	public string CustomerName { get; private set; } = string.Empty;
	public decimal TotalAmount { get; private set; }
	public OrderStatus Status { get; private set; }

	// react from retry protection
	public string IdempotencyKey { get; private set; } = string.Empty;

	public DateTime CreatedAtUtc { get; private set; }
	public DateTime? ProcessedAtUtc { get; private set; }
	public string? FailureReason { get; private set; }

	// Private constructor needed for EF Core
	private Order() { }

	public static Order Create(string customerName, decimal totalAmount, string idempotencyKey)
	{
		if (string.IsNullOrWhiteSpace(customerName))
		{
			throw new ArgumentException("Customer name is required", nameof(customerName));
		}

		if (totalAmount <= 0)
		{
			throw new ArgumentException("Total amount must be greater than zero", nameof(totalAmount));
		}

		if (string.IsNullOrWhiteSpace(idempotencyKey))
		{
			throw new ArgumentException("Idempotency key is required", nameof(idempotencyKey));
		}

		return new Order
		{
			Id = Guid.CreateVersion7(), // Сортируемый UUID v7 — идеален для кластерного индекса MS SQL и Keyset-пагинации
			CustomerName = customerName,
			TotalAmount = totalAmount,
			IdempotencyKey = idempotencyKey,
			Status = OrderStatus.Pending,
			CreatedAtUtc = DateTime.UtcNow
		};
	}

	public void MarkAsProcessing() => Status = OrderStatus.Processing;

	public void MarkAsCompleted()
	{
		Status = OrderStatus.Completed;
		ProcessedAtUtc = DateTime.UtcNow;
	}

	public void MarkAsFailed(string reason)
	{
		Status = OrderStatus.Failed;
		FailureReason = reason;
		ProcessedAtUtc = DateTime.UtcNow;
	}
}
