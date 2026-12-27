using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using OrderFlow.Application.Orders;

namespace OrderFlow.Api.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
[Produces("application/json")]
public sealed class OrdersController(IOrderService orderService) : ControllerBase
{
	/// <summary>
	/// Get a paginated list of orders with optional search and cursor-based pagination.
	/// </summary>
	[HttpGet]
	[ProducesResponseType(typeof(PagedOrdersResponse), StatusCodes.Status200OK)]
	public async Task<ActionResult<PagedOrdersResponse>> GetOrders(
		[FromQuery] Guid? cursor,
		[FromQuery] int pageSize = 20,
		[FromQuery] string? search = null,
		CancellationToken cancellationToken = default)
	{
		var result = await orderService.GetOrdersAsync(cursor, pageSize, search, cancellationToken);
		return Ok(result);
	}

	/// <summary>
	/// Get a specific order by its unique identifier (GUID). Returns 404 if the order is not found.
	/// </summary>
	[HttpGet("{id:guid}")]
	[ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
	[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
	public async Task<ActionResult<OrderResponse>> GetOrderById(
		Guid id,
		CancellationToken cancellationToken = default)
	{
		var order = await orderService.GetOrderByIdAsync(id, cancellationToken);
		if (order is null)
		{
			return NotFound(new ProblemDetails
			{
				Title = "Order not found",
				Detail = $"Order with ID '{id}' was not found.",
				Status = StatusCodes.Status404NotFound
			});
		}

		return Ok(order);
	}

	/// <summary>
	/// Create a new order (asynchronous processing via RabbitMQ)
	/// </summary>
	[HttpPost]
	[ProducesResponseType(typeof(OrderResponse), StatusCodes.Status202Accepted)]
	[ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
	[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
	public async Task<ActionResult<OrderResponse>> CreateOrder(
		[FromBody] CreateOrderRequest request,
		[FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey,
		CancellationToken cancellationToken = default)
	{
		var (order, isCreated) = await orderService.CreateOrderAsync(request, idempotencyKey, cancellationToken);

		if (!isCreated)
		{
			return Ok(order);
		}

		return AcceptedAtAction(nameof(GetOrderById), new { id = order.Id }, order);
	}
}
