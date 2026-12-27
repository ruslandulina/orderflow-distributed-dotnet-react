using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderFlow.Domain.Entities;

namespace OrderFlow.Infrastructure.Persistence;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
	public void Configure(EntityTypeBuilder<Order> builder)
	{
		builder.ToTable("Orders");

		builder.HasKey(o => o.Id);
		// Disable Guid generation on the DB side, because we generate sortable UUID v7 in code
		builder.Property(o => o.Id).ValueGeneratedNever();

		builder.Property(o => o.CustomerName)
			.IsRequired()
			.HasMaxLength(200);

		builder.Property(o => o.TotalAmount)
			.HasPrecision(18, 2);

		builder.Property(o => o.IdempotencyKey)
			.IsRequired()
			.HasMaxLength(100);

		builder.Property(o => o.FailureReason)
			.HasMaxLength(1000);

		// Unique index on IdempotencyKey: protects against duplicates even at the DB level during race conditions
		builder.HasIndex(o => o.IdempotencyKey)
			.IsUnique();

		// Index for fast search by customer name
		builder.HasIndex(o => o.CustomerName);
	}
}
