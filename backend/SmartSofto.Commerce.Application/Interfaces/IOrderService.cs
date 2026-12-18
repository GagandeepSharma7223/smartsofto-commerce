using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Application.Interfaces
{
    public interface IOrderService
    {
        Task<IReadOnlyList<OrderViewModel>> GetOrdersAsync(int tenantId, string? userId, bool isAdmin);
        Task<OrderViewModel?> GetOrderAsync(int tenantId, int id, string? userId, bool isAdmin, bool includeDeliveryPhone = true);
        Task<CartPriceViewModel> PriceCartAsync(int tenantId, PriceCartRequest request, bool onlineOnly = false, string? userId = null);
        Task<OrderCreateResult> CreateOrderAsync(int tenantId, MultiOrderRequest request, bool allowBackdating, bool onlineOnly = false);
        Task<bool> UpdateOrderAsync(int tenantId, int id, UpdateOrderRequest request);
        Task<OrderStatusResult?> UpdateOrderStatusAsync(int tenantId, int id, OrderStatus newStatus, string? userId);
        Task<DeliveryBookingResult?> RecordDeliveryBookingAsync(int tenantId, int id, DeliveryBookingRequest request);
        Task<OrderCancellationView?> GetCancellationAsync(int tenantId, int id, string userId, bool isAdmin);
        Task<OrderCancellationView?> RequestCancellationAsync(int tenantId, int id, string userId, bool isAdmin, RequestCancellation request);
        Task<OrderCancellationView?> DecideCancellationAsync(int tenantId, int id, string userId, Guid requestId, DecideCancellation decision);
        Task<OrderRefundView?> GetRefundsAsync(int tenantId, int id);
        Task<OrderRefundView?> RequestRefundAsync(int tenantId, int id, string userId, RequestOrderRefund request);
        Task<bool> RecheckRefundAsync(int tenantId, int id, Guid refundId);
        Task<bool> DeleteOrderAsync(int tenantId, int id, string? userId);
    }
}
