using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OrderFlow.Application.Abstractions;
using OrderFlow.Infrastructure.Persistence;

namespace OrderFlow.Infrastructure;

public static class DependencyInjection
{
	public static IServiceCollection AddInfrastructure(
		this IServiceCollection services,
		IConfiguration configuration,
		Action<IBusRegistrationConfigurator>? configureConsumers = null,
		Action<IReceiveEndpointConfigurator>? configureReceiveEndpoint = null)
	{
		// 1. Configure MS SQL Server + EF Core
		var connectionString = configuration.GetConnectionString("DefaultConnection")
			?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

		services.AddDbContext<ApplicationDbContext>(options =>
			options.UseSqlServer(connectionString, sqlOptions =>
			{
				sqlOptions.EnableRetryOnFailure(maxRetryCount: 3);
			}));

		services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());

		// 2. Configure MassTransit + RabbitMQ + Transactional Outbox
		services.AddMassTransit(busConfig =>
		{
			busConfig.SetKebabCaseEndpointNameFormatter();

			// Register microservice-specific consumers passed from Api or Worker
			configureConsumers?.Invoke(busConfig);

			// Enable Transactional Outbox on top of EF Core
			busConfig.AddEntityFrameworkOutbox<ApplicationDbContext>(outbox =>
			{
				outbox.UseSqlServer();
				outbox.UseBusOutbox();
			});

			busConfig.AddConfigureEndpointsCallback((context, _, endpoint) =>
			{
				configureReceiveEndpoint?.Invoke(endpoint);
				endpoint.UseEntityFrameworkOutbox<ApplicationDbContext>(context);
			});

			busConfig.UsingRabbitMq((context, cfg) =>
			{
				var rabbitHost = configuration["RabbitMq:Host"] ?? "localhost";
				var rabbitUser = configuration["RabbitMq:Username"]
					?? throw new InvalidOperationException("Configuration 'RabbitMq:Username' not found.");
				var rabbitPass = configuration["RabbitMq:Password"]
					?? throw new InvalidOperationException("Configuration 'RabbitMq:Password' not found.");

				cfg.Host(rabbitHost, "/", h =>
				{
					h.Username(rabbitUser);
					h.Password(rabbitPass);
				});

				cfg.ConfigureEndpoints(context);
			});
		});

		return services;
	}
}
