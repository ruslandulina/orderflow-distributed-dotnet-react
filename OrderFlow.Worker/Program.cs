using MassTransit;
using OrderFlow.Infrastructure;
using OrderFlow.Worker.Consumers;
using OrderFlow.Worker.Messages;

var builder = Host.CreateApplicationBuilder(args);

// Register shared infrastructure and Worker-specific RabbitMQ consumer
builder.Services.AddInfrastructure(builder.Configuration, busConfig =>
{
	busConfig.AddConsumer<OrderCreatedConsumer>();
	busConfig.AddConsumer<ProcessOrderConsumer>().Endpoint(endpoint => endpoint.Name = ProcessOrder.QueueName);
	busConfig.AddConsumer<ProcessOrderFaultConsumer>().Endpoint(endpoint => endpoint.Name = ProcessOrder.FaultQueueName);
}, endpoint => endpoint.UseMessageRetry(r => r.Intervals(1000, 3000, 5000)));

var host = builder.Build();
host.Run();
