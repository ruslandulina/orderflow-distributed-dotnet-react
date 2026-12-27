using MassTransit;
using OrderFlow.Infrastructure;
using OrderFlow.Worker.Consumers;

var builder = Host.CreateApplicationBuilder(args);

// Register shared infrastructure and Worker-specific RabbitMQ consumer
builder.Services.AddInfrastructure(builder.Configuration, busConfig =>
{
	busConfig.AddConsumer<OrderCreatedConsumer>(consumerConfig =>
	{
		// Retry 3 times with intervals (1s, 3s, 5s) before moving to _error (DLQ)
		consumerConfig.UseMessageRetry(r => r.Intervals(1000, 3000, 5000));
	});
});

var host = builder.Build();
host.Run();
