using OrderFlow.Application;
using OrderFlow.Infrastructure;
using Scalar.AspNetCore;
using OrderFlow.Api.Consumers;
using OrderFlow.Api.Hubs;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, busConfig =>
{
	busConfig.AddConsumer<OrderStatusChangedConsumer>();
});

builder.Services.AddControllers();
builder.Services.AddHealthChecks();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

// <-- Adds IHubContext<OrderHub> to DI container
var signalRBuilder = builder.Services.AddSignalR();

// Enable Azure SignalR Service only when connection string is provided (e.g. in AKS)
var azureSignalRConnection = builder.Configuration["Azure:SignalR:ConnectionString"];
if (!string.IsNullOrWhiteSpace(azureSignalRConnection))
{
	signalRBuilder.AddAzureSignalR(azureSignalRConnection);
}


builder.Services.AddCors(options =>
{
	options.AddPolicy("FrontendPolicy", policy =>
	{
		policy.WithOrigins("http://localhost:5173", "http://localhost:3000")
			  .AllowAnyHeader()
			  .AllowAnyMethod()
			  .AllowCredentials();
	});
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
	app.MapOpenApi();
	app.MapScalarApiReference();
}

//app.UseHttpsRedirection();
app.UseCors("FrontendPolicy");
app.UseAuthorization();
app.MapControllers();
//Browser → API → SQL Server → RabbitMQ → Worker
//                                           ↓
//Browser ← SignalR ← API consumer ← RabbitMQ
//    ↓
//Fetch updated orders from API
app.MapHub<OrderHub>("/hubs/orders");
app.MapHealthChecks("/health");

app.Run();
