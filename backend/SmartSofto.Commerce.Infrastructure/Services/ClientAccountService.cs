using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services
{
    public class ClientAccountService : IClientAccountService
    {
        private const int MaxBackdateDays = 7;
        private readonly ApplicationDbContext _context;

        public ClientAccountService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<decimal> GetAvailableCreditAsync(int tenantId, int clientId)
        {
            return (await GetClientBalanceAsync(tenantId, clientId)).AvailableCredit;
        }

        public async Task<ClientCreditBalanceDto> GetClientBalanceAsync(int tenantId, int clientId)
        {
            var balance = (await GetClientBalancesCoreAsync(tenantId, clientId)).SingleOrDefault();
            return balance ?? throw new InvalidOperationException("Client not found.");
        }

        public async Task<IReadOnlyList<ClientCreditBalanceDto>> GetClientBalancesAsync(int tenantId)
        {
            return await GetClientBalancesCoreAsync(tenantId, null);
        }

        public async Task<IReadOnlyList<ClientAccountTransactionDto>> GetClientLedgerAsync(int tenantId, int clientId)
        {
            await EnsureClientExistsAsync(tenantId, clientId);

            var transactions = await _context.ClientAccountTransactions
                .AsNoTracking()
                .Where(t => t.TenantId == tenantId && t.ClientId == clientId)
                .OrderByDescending(t => t.EffectiveDate)
                .ThenByDescending(t => t.CreatedUtc)
                .ThenByDescending(t => t.Id)
                .ToListAsync();

            return transactions.Select(Map).ToList();
        }

        public async Task<ClientAccountTransactionDto> RecordAdvancePaymentAsync(int tenantId, int clientId, AdminCreateAdvancePaymentRequest request)
        {
            FinancialWrite.ValidateAmount(request.Amount, "Advance payment amount");
            FinancialWrite.ValidateManualMethod(request.PaymentMethod);

            var effectiveDate = NormalizeEffectiveDate(request.EffectiveDate, request.Note);
            await using var write = await FinancialWrite.BeginAsync(_context);
            await FinancialWrite.LockClientAsync(_context, tenantId, clientId);
            await EnsureClientExistsAsync(tenantId, clientId);

            var transaction = new ClientAccountTransaction
            {
                ClientId = clientId,
                TenantId = tenantId,
                Type = ClientAccountTransactionType.AdvanceReceived,
                Amount = request.Amount,
                PaymentMethod = request.PaymentMethod,
                ReferenceType = "AdvancePayment",
                ReferenceId = null,
                ReferenceNumber = string.IsNullOrWhiteSpace(request.ReferenceNumber) ? null : request.ReferenceNumber.Trim(),
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                EffectiveDate = effectiveDate,
                CreatedUtc = DateTime.UtcNow
            };

            _context.ClientAccountTransactions.Add(transaction);
            await _context.SaveChangesAsync();
            if (write != null) await write.CommitAsync();

            return Map(transaction);
        }

        public async Task<ClientAccountTransactionDto> ApplyCreditAsync(int tenantId, int clientId, decimal amount, string referenceType, string? referenceId, string? note, DateTime effectiveDate)
        {
            FinancialWrite.ValidateAmount(amount, "Applied credit amount");
            await using var write = await FinancialWrite.BeginAsync(_context);
            await FinancialWrite.LockClientAsync(_context, tenantId, clientId);
            await EnsureClientExistsAsync(tenantId, clientId);
            var normalizedReferenceType = string.IsNullOrWhiteSpace(referenceType) ? "Order" : referenceType.Trim();
            if (normalizedReferenceType == "Order" && referenceId != null && await _context.ClientAccountTransactions.AnyAsync(
                t => t.TenantId == tenantId && t.ClientId == clientId && t.Type == ClientAccountTransactionType.CreditApplied
                    && t.ReferenceType == normalizedReferenceType && t.ReferenceId == referenceId))
                throw new InvalidOperationException("Credit was already applied to this order.");

            var available = await GetAvailableCreditAsync(tenantId, clientId);
            if (amount > available)
            {
                throw new InvalidOperationException($"Applied credit amount cannot exceed available balance of {available:0.00}.");
            }

            var transaction = new ClientAccountTransaction
            {
                ClientId = clientId,
                TenantId = tenantId,
                Type = ClientAccountTransactionType.CreditApplied,
                Amount = amount,
                ReferenceType = normalizedReferenceType,
                ReferenceId = referenceId,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                EffectiveDate = effectiveDate.Date,
                CreatedUtc = DateTime.UtcNow
            };

            _context.ClientAccountTransactions.Add(transaction);
            await _context.SaveChangesAsync();
            if (write != null) await write.CommitAsync();

            return Map(transaction);
        }

        public async Task<ClientAccountTransactionDto> RecordAdjustmentCreditAsync(int tenantId, int clientId, decimal amount, string referenceType, string? referenceId, string? referenceNumber, string? note, DateTime effectiveDate)
        {
            FinancialWrite.ValidateAmount(amount, "Credit amount");
            await using var write = await FinancialWrite.BeginAsync(_context);
            await FinancialWrite.LockClientAsync(_context, tenantId, clientId);
            await EnsureClientExistsAsync(tenantId, clientId);

            var transaction = new ClientAccountTransaction
            {
                ClientId = clientId,
                TenantId = tenantId,
                Type = ClientAccountTransactionType.Adjustment,
                Amount = amount,
                ReferenceType = string.IsNullOrWhiteSpace(referenceType) ? "OrderAdjustment" : referenceType.Trim(),
                ReferenceId = referenceId,
                ReferenceNumber = string.IsNullOrWhiteSpace(referenceNumber) ? null : referenceNumber.Trim(),
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                EffectiveDate = effectiveDate.Date,
                CreatedUtc = DateTime.UtcNow
            };

            _context.ClientAccountTransactions.Add(transaction);
            await _context.SaveChangesAsync();
            if (write != null) await write.CommitAsync();

            return Map(transaction);
        }

        public async Task<ClientAccountTransactionDto?> RestoreCreditAsync(int tenantId, int clientId, decimal amount, string referenceType, string? referenceId, string? referenceNumber, string? note, DateTime effectiveDate)
        {
            if (amount <= 0)
            {
                return null;
            }

            FinancialWrite.ValidateAmount(amount, "Credit restoration amount");
            await using var write = await FinancialWrite.BeginAsync(_context);
            await FinancialWrite.LockClientAsync(_context, tenantId, clientId);
            await EnsureClientExistsAsync(tenantId, clientId);

            var normalizedReferenceType = string.IsNullOrWhiteSpace(referenceType) ? "Order" : referenceType.Trim();
            var alreadyRestored = await _context.ClientAccountTransactions
                .Where(t => t.TenantId == tenantId
                    && t.ClientId == clientId
                    && t.Type == ClientAccountTransactionType.CreditRestored
                    && t.ReferenceType == normalizedReferenceType
                    && t.ReferenceId == referenceId)
                .SumAsync(t => (decimal?)t.Amount) ?? 0m;

            var remainingToRestore = amount - alreadyRestored;
            if (remainingToRestore <= 0)
            {
                return null;
            }

            var transaction = new ClientAccountTransaction
            {
                ClientId = clientId,
                TenantId = tenantId,
                Type = ClientAccountTransactionType.CreditRestored,
                Amount = remainingToRestore,
                ReferenceType = normalizedReferenceType,
                ReferenceId = referenceId,
                ReferenceNumber = string.IsNullOrWhiteSpace(referenceNumber) ? null : referenceNumber.Trim(),
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                EffectiveDate = effectiveDate.Date,
                CreatedUtc = DateTime.UtcNow
            };

            _context.ClientAccountTransactions.Add(transaction);
            await _context.SaveChangesAsync();
            if (write != null) await write.CommitAsync();

            return Map(transaction);
        }

        private async Task EnsureClientExistsAsync(int tenantId, int clientId)
        {
            var exists = await _context.Clients.AnyAsync(c => c.Id == clientId && c.TenantId == tenantId);
            if (!exists)
            {
                throw new InvalidOperationException("Client not found.");
            }
        }

        private async Task<IReadOnlyList<ClientCreditBalanceDto>> GetClientBalancesCoreAsync(int tenantId, int? clientId)
        {
            var clientsQuery = _context.Clients
                .AsNoTracking()
                .Where(c => c.TenantId == tenantId);
            if (clientId.HasValue)
            {
                clientsQuery = clientsQuery.Where(c => c.Id == clientId.Value);
            }

            var clients = await clientsQuery
                .Select(c => new { c.Id, c.Name })
                .ToListAsync();
            if (clients.Count == 0)
            {
                return Array.Empty<ClientCreditBalanceDto>();
            }

            var clientIds = clients.Select(c => c.Id).ToList();
            var transactions = await _context.ClientAccountTransactions
                .AsNoTracking()
                .Where(t => t.TenantId == tenantId && clientIds.Contains(t.ClientId))
                .ToListAsync();
            var creditByClient = transactions
                .GroupBy(t => t.ClientId)
                .ToDictionary(g => g.Key, g => Math.Max(g.Sum(GetSignedAmount), 0m));

            var orders = await _context.Orders
                .AsNoTracking()
                .Where(o => o.TenantId == tenantId
                    && clientIds.Contains(o.ClientId)
                    && o.Status != OrderStatus.Cancelled)
                .Select(o => new { o.Id, o.ClientId, o.TotalAmount, o.AmountPaid, o.AppliedCreditAmount })
                .ToListAsync();
            var orderIds = orders.Select(o => o.Id).ToList();
            var adjustments = await _context.OrderAdjustments
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId && orderIds.Contains(a.OrderId))
                .Select(a => new { a.OrderId, a.Amount })
                .ToListAsync();
            var adjustmentByOrder = adjustments
                .GroupBy(a => a.OrderId)
                .ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
            var outstandingByClient = orders
                .GroupBy(o => o.ClientId)
                .ToDictionary(
                    g => g.Key,
                    g => g.Sum(o => Math.Max(
                        Math.Max(o.TotalAmount - adjustmentByOrder.GetValueOrDefault(o.Id, 0m), 0m)
                            - o.AmountPaid
                            - o.AppliedCreditAmount,
                        0m)));

            return clients.Select(c => new ClientCreditBalanceDto
            {
                ClientId = c.Id,
                ClientName = c.Name,
                AvailableCredit = creditByClient.GetValueOrDefault(c.Id, 0m),
                OutstandingAmount = outstandingByClient.GetValueOrDefault(c.Id, 0m)
            }).ToList();
        }

        private static decimal GetSignedAmount(ClientAccountTransaction transaction)
        {
            return transaction.Type switch
            {
                ClientAccountTransactionType.AdvanceReceived => transaction.Amount,
                ClientAccountTransactionType.CreditApplied => -transaction.Amount,
                ClientAccountTransactionType.Refund => -transaction.Amount,
                ClientAccountTransactionType.Adjustment => transaction.Amount,
                ClientAccountTransactionType.CreditRestored => transaction.Amount,
                ClientAccountTransactionType.RefundToCredit => transaction.Amount,
                _ => 0m
            };
        }

        private static DateTime NormalizeEffectiveDate(DateTime? requestedDate, string? note)
        {
            var today = GetBusinessToday();
            var effectiveDate = requestedDate?.Date ?? today;

            if (effectiveDate > today)
            {
                throw new InvalidOperationException("Future-dated advance payments are not allowed.");
            }

            var daysBack = (today - effectiveDate).Days;
            if (daysBack > MaxBackdateDays)
            {
                throw new InvalidOperationException("Backdated advance payments older than 7 days are not allowed.");
            }

            if (daysBack > 0 && string.IsNullOrWhiteSpace(note))
            {
                throw new InvalidOperationException("Backdated advance payments require a note.");
            }

            return effectiveDate;
        }

        private static DateTime GetBusinessToday()
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.Local).Date;
        }

        private static ClientAccountTransactionDto Map(ClientAccountTransaction transaction)
        {
            return new ClientAccountTransactionDto
            {
                Id = transaction.Id,
                ClientId = transaction.ClientId,
                TenantId = transaction.TenantId,
                Type = transaction.Type,
                Amount = transaction.Amount,
                PaymentMethod = transaction.PaymentMethod,
                ReferenceType = transaction.ReferenceType,
                ReferenceId = transaction.ReferenceId,
                ReferenceNumber = transaction.ReferenceNumber,
                Note = transaction.Note,
                EffectiveDate = transaction.EffectiveDate,
                CreatedUtc = transaction.CreatedUtc
            };
        }
    }
}
