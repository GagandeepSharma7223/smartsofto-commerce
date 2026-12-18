using System.ComponentModel.DataAnnotations;

namespace SmartSofto.Commerce.Domain.Models;

public sealed class OrderStatusChange
{
    public int Id { get; set; }
    public int TenantId { get; init; }
    public int OrderId { get; init; }
    public OrderStatus PreviousStatus { get; init; }
    public OrderStatus NewStatus { get; init; }
    public DateTime ChangedAtUtc { get; init; }

    [MaxLength(450)]
    public string? ChangedByUserId { get; init; }
}
