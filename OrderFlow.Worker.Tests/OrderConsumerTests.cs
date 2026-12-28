using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using OrderFlow.Application.Orders;
using OrderFlow.Domain.Entities;
using OrderFlow.Infrastructure.Persistence;
using OrderFlow.Worker.Consumers;
using OrderFlow.Worker.Messages;

namespace OrderFlow.Worker.Tests;

public class OrderConsumerTests
{
	private static ApplicationDbContext CreateDbContext() =>
		new(new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseInMemoryDatabase(Guid.NewGuid().ToString())
			.Options);

	private static Mock<ConsumeContext<OrderCreatedEvent>> CreateOrderContext(Order order, Mock<ISendEndpoint> endpoint)
	{
		var context = new Mock<ConsumeContext<OrderCreatedEvent>>();
		context.SetupGet(x => x.Message).Returns(
			new OrderCreatedEvent(order.Id, order.CustomerName, order.TotalAmount, order.CreatedAtUtc));
		context.Setup(x => x.GetSendEndpoint(new Uri($"queue:{ProcessOrder.QueueName}")))
			.ReturnsAsync(endpoint.Object);
		return context;
	}

	[Fact]
	public async Task CreatedOrder_TransitionsToProcessingAndSchedulesWork()
	{
		await using var db = CreateDbContext();
		var order = Order.Create("Customer", 10m, "order-1");
		db.Orders.Add(order);
		await db.SaveChangesAsync();
		var endpoint = new Mock<ISendEndpoint>();
		var context = CreateOrderContext(order, endpoint);
		IPipe<SendContext<ProcessOrder>>? processPipe = null;
		endpoint.Setup(x => x.Send(It.IsAny<ProcessOrder>(), It.IsAny<IPipe<SendContext<ProcessOrder>>>(),
				It.IsAny<CancellationToken>()))
			.Callback<ProcessOrder, IPipe<SendContext<ProcessOrder>>, CancellationToken>((_, pipe, _) => processPipe = pipe)
			.Returns(Task.CompletedTask);
		var consumer = new OrderCreatedConsumer(db, NullLogger<OrderCreatedConsumer>.Instance);

		await consumer.Consume(context.Object);

		Assert.Equal(OrderStatus.Processing, order.Status);
		context.Verify(x => x.Publish(
			It.Is<OrderStatusChangedEvent>(e => e.OrderId == order.Id && e.NewStatus == OrderStatus.Processing),
			It.IsAny<CancellationToken>()), Times.Once);
		endpoint.Verify(x => x.Send(It.Is<ProcessOrder>(e => e.OrderId == order.Id),
			It.IsAny<IPipe<SendContext<ProcessOrder>>>(), It.IsAny<CancellationToken>()), Times.Once);
		var sendContext = new Mock<SendContext<ProcessOrder>>();
		sendContext.SetupProperty(x => x.MessageId);
		sendContext.SetupProperty(x => x.FaultAddress);
		Assert.NotNull(processPipe);
		await processPipe.Send(sendContext.Object);
		Assert.Equal(order.Id, sendContext.Object.MessageId);
		Assert.Equal(new Uri($"queue:{ProcessOrder.FaultQueueName}"), sendContext.Object.FaultAddress);
	}

	[Theory]
	[InlineData(OrderStatus.Completed)]
	[InlineData(OrderStatus.Failed)]
	public async Task CreatedOrder_Terminal_DoesNotScheduleWork(OrderStatus status)
	{
		await using var db = CreateDbContext();
		var order = Order.Create("Customer", 10m, "order-1");
		if (status == OrderStatus.Completed) order.MarkAsCompleted();
		else order.MarkAsFailed("failure");
		db.Orders.Add(order);
		await db.SaveChangesAsync();
		var endpoint = new Mock<ISendEndpoint>();
		var context = CreateOrderContext(order, endpoint);
		var consumer = new OrderCreatedConsumer(db, NullLogger<OrderCreatedConsumer>.Instance);

		await consumer.Consume(context.Object);

		Assert.Equal(status, order.Status);
		endpoint.Verify(x => x.Send(It.IsAny<ProcessOrder>(), It.IsAny<IPipe<SendContext<ProcessOrder>>>(),
			It.IsAny<CancellationToken>()), Times.Never);
		context.Verify(x => x.Publish(It.IsAny<OrderStatusChangedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task CreatedOrder_AlreadyProcessing_ReschedulesWithoutAnotherStatusEvent()
	{
		await using var db = CreateDbContext();
		var order = Order.Create("Customer", 10m, "order-1");
		order.MarkAsProcessing();
		db.Orders.Add(order);
		await db.SaveChangesAsync();
		var endpoint = new Mock<ISendEndpoint>();
		var context = CreateOrderContext(order, endpoint);
		var consumer = new OrderCreatedConsumer(db, NullLogger<OrderCreatedConsumer>.Instance);

		await consumer.Consume(context.Object);

		Assert.Equal(OrderStatus.Processing, order.Status);
		endpoint.Verify(x => x.Send(It.Is<ProcessOrder>(e => e.OrderId == order.Id),
			It.IsAny<IPipe<SendContext<ProcessOrder>>>(), It.IsAny<CancellationToken>()), Times.Once);
		context.Verify(x => x.Publish(It.IsAny<OrderStatusChangedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Theory]
	[InlineData(OrderStatus.Completed)]
	[InlineData(OrderStatus.Failed)]
	public async Task ProcessOrder_Terminal_DoesNotProcessOrPublish(OrderStatus status)
	{
		await using var db = CreateDbContext();
		var order = Order.Create("Customer", 10m, "order-1");
		if (status == OrderStatus.Completed) order.MarkAsCompleted();
		else order.MarkAsFailed("failure");
		db.Orders.Add(order);
		await db.SaveChangesAsync();
		var context = new Mock<ConsumeContext<ProcessOrder>>();
		context.SetupGet(x => x.Message).Returns(new ProcessOrder(order.Id));
		var consumer = new ProcessOrderConsumer(db, NullLogger<ProcessOrderConsumer>.Instance);

		await consumer.Consume(context.Object);

		Assert.Equal(status, order.Status);
		context.Verify(x => x.Publish(It.IsAny<OrderStatusChangedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ProcessingFault_MarksProcessingOrderFailed_ButDoesNotOverwriteCompleted(bool completed)
	{
		await using var db = CreateDbContext();
		var order = Order.Create("Customer", 10m, "order-1");
		order.MarkAsProcessing();
		if (completed) order.MarkAsCompleted();
		db.Orders.Add(order);
		await db.SaveChangesAsync();

		var exception = new Mock<ExceptionInfo>();
		exception.SetupGet(x => x.Message).Returns("Processing failed");
		var fault = new Mock<Fault<ProcessOrder>>();
		fault.SetupGet(x => x.Message).Returns(new ProcessOrder(order.Id));
		fault.SetupGet(x => x.Exceptions).Returns([exception.Object]);
		var context = new Mock<ConsumeContext<Fault<ProcessOrder>>>();
		context.SetupGet(x => x.Message).Returns(fault.Object);
		var consumer = new ProcessOrderFaultConsumer(db, NullLogger<ProcessOrderFaultConsumer>.Instance);

		await consumer.Consume(context.Object);

		Assert.Equal(completed ? OrderStatus.Completed : OrderStatus.Failed, order.Status);
		context.Verify(x => x.Publish(
			It.Is<OrderStatusChangedEvent>(e => e.NewStatus == OrderStatus.Failed && e.FailureReason == "Processing failed"),
			It.IsAny<CancellationToken>()), completed ? Times.Never : Times.Once);
	}
}
