using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace OrderFlow.Api.Tests;

public class OpenApiTests : IDisposable
{
	private readonly Dictionary<string, string?> originalEnvironment = new();

	public OpenApiTests()
	{
		var testSettings = new Dictionary<string, string>
		{
			["ConnectionStrings__DefaultConnection"] = "Server=192.0.2.1;Database=OpenApiTest",
			["RabbitMq__Host"] = "192.0.2.1",
			["RabbitMq__Username"] = "unused",
			["RabbitMq__Password"] = "unused",
			["Azure__SignalR__ConnectionString"] = " "
		};
		foreach (var (key, value) in testSettings)
		{
			originalEnvironment[key] = Environment.GetEnvironmentVariable(key);
			Environment.SetEnvironmentVariable(key, value);
		}
	}

	public void Dispose()
	{
		foreach (var (key, value) in originalEnvironment)
		{
			Environment.SetEnvironmentVariable(key, value);
		}
	}

	private static WebApplicationFactory<Program> CreateFactory(string environment) =>
		new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
		{
			builder.UseEnvironment(environment);
			builder.ConfigureServices(services =>
			{
				var hostedServices = services
					.Where(descriptor => descriptor.ServiceType == typeof(IHostedService)
						&& descriptor.ImplementationType?.Assembly.GetName().Name?.StartsWith("MassTransit") == true)
					.ToArray();
				Assert.NotEmpty(hostedServices);
				foreach (var hostedService in hostedServices)
				{
					services.Remove(hostedService);
				}
			});
		});

	[Fact]
	public async Task Development_ExposesOpenApiDocumentAndScalar()
	{
		await using var factory = CreateFactory("Development");
		using var client = factory.CreateClient();

		using var response = await client.GetAsync("/openapi/v1.json");
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		using var document = await response.Content.ReadFromJsonAsync<JsonDocument>();
		Assert.NotNull(document);
		Assert.True(document.RootElement.GetProperty("paths").TryGetProperty("/api/v1/Orders", out _));
		using var scalarResponse = await client.GetAsync("/scalar/v1");
		Assert.Equal(HttpStatusCode.OK, scalarResponse.StatusCode);
	}

	[Fact]
	public async Task Production_DoesNotExposeOpenApiOrScalar()
	{
		await using var factory = CreateFactory("Production");
		using var client = factory.CreateClient();

		using var openApiResponse = await client.GetAsync("/openapi/v1.json");
		using var scalarResponse = await client.GetAsync("/scalar/v1");
		Assert.Equal(HttpStatusCode.NotFound, openApiResponse.StatusCode);
		Assert.Equal(HttpStatusCode.NotFound, scalarResponse.StatusCode);
	}
}
