using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SmartSofto.Commerce.Application.DTOs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class UpdateSaleRequest
{
    [StringLength(500)]
    public required string? Notes { get; init; }
}
