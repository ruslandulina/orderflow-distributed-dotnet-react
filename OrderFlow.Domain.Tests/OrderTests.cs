using OrderFlow.Domain.Entities;

namespace OrderFlow.Domain.Tests;

public class OrderTests
{
	[Fact]
	public void Create_WithZeroAmount_ThrowsArgumentException()
	{
		var exception = Assert.Throws<ArgumentException>(() =>
			Order.Create("Customer", 0m, "order-1"));

		Assert.Equal("totalAmount", exception.ParamName);
	}
}
