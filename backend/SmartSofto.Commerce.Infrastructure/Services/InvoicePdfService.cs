using System.Globalization;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services
{
    public class InvoicePdfService : IInvoicePdfService
    {
        private const string BrandGreen = "#2F6B3F";
        private const string PaleGreen = "#EDF6E9";
        private const string BorderColor = "#1F2937";
        private const string UpiQrAssetRelativePath = "Assets/standard-paneer-upi-qr.jpeg";
        private readonly ApplicationDbContext _context;

        public InvoicePdfService(ApplicationDbContext context)
        {
            _context = context;
            QuestPDF.Settings.License = LicenseType.Community;
        }

        public async Task<InvoicePdfResult?> GenerateInvoicePdfAsync(int tenantId, int invoiceId)
        {
            var invoice = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.TenantId == tenantId && i.Id == invoiceId)
                .Include(i => i.SellerProfile)
                .Include(i => i.Order)
                    .ThenInclude(o => o!.Client)
                .Include(i => i.Order)
                    .ThenInclude(o => o!.Product)
                .Include(i => i.Order)
                    .ThenInclude(o => o!.Items)
                        .ThenInclude(item => item.Product)
                .FirstOrDefaultAsync();

            if (invoice == null)
            {
                return null;
            }

            IReadOnlyList<Order> consolidatedOrders = [];
            IReadOnlyList<ConsolidatedInvoiceOrderGroup> consolidatedGroups = [];
            if (invoice.IsConsolidated)
            {
                consolidatedOrders = await _context.Orders
                    .AsNoTracking()
                    .Where(order => order.TenantId == tenantId
                        && _context.ConsolidatedInvoiceOrders.Any(link =>
                            link.TenantId == tenantId
                            && link.InvoiceId == invoice.Id
                            && link.OrderId == order.Id))
                    .Include(order => order.Client)
                    .Include(order => order.Items)
                    .OrderBy(order => order.OrderDate)
                    .ThenBy(order => order.Id)
                    .ToListAsync();
                if (consolidatedOrders.Count == 0)
                {
                    return null;
                }

                consolidatedGroups = BuildConsolidatedGroups(consolidatedOrders);
            }
            else if (invoice.Order == null || invoice.Order.TenantId != tenantId)
            {
                return null;
            }

            var sellerProfile = invoice.SellerProfile is { } assignedSeller && assignedSeller.TenantId == tenantId
                ? assignedSeller : await _context.SellerProfiles
                .AsNoTracking()
                .Where(profile => profile.TenantId == tenantId)
                .OrderBy(profile => profile.Id)
                .FirstOrDefaultAsync();

            if (sellerProfile == null)
            {
                throw new InvalidOperationException("Seller profile is not configured for invoice PDF generation.");
            }

            var rows = invoice.IsConsolidated
                ? consolidatedGroups.SelectMany(group => group.Rows).ToList()
                : BuildRows(invoice.Order!);
            var settlement = invoice.IsConsolidated
                ? await GetConsolidatedPresentationSettlementAsync(tenantId, invoice)
                : await GetPresentationSettlementAsync(tenantId, invoice, invoice.Order!);
            var orderIds = invoice.IsConsolidated ? consolidatedOrders.Select(order => order.Id).ToArray() : [invoice.Order!.Id];
            var refundedPaise = await _context.RazorpayRefunds.Where(r => r.Checkout.TenantId == tenantId
                && r.Checkout.OrderId.HasValue && orderIds.Contains(r.Checkout.OrderId.Value)
                && r.PaymentInvoiceId != null && r.Status == RazorpayRefundStatus.Processed)
                .SumAsync(r => (long?)r.AmountPaise) ?? 0;
            settlement = settlement with { RazorpayRefundedAmount = refundedPaise / 100m };
            var isReceipt = !invoice.IsConsolidated && await _context.InvoicePaymentAllocations.AnyAsync(a =>
                a.TenantId == tenantId && a.SourcePaymentInvoiceId == invoice.Id && a.TargetInvoice!.TenantId == tenantId);
            var pdf = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(24);
                    page.DefaultTextStyle(text => text.FontSize(9).FontColor(Colors.Grey.Darken4));

                    page.Header().Element(header =>
                    {
                        if (invoice.IsConsolidated)
                        {
                            ComposeConsolidatedHeader(header, invoice, sellerProfile);
                        }
                        else
                        {
                            ComposeHeader(header, invoice, sellerProfile, isReceipt);
                        }
                    });
                    page.Content().Element(content =>
                    {
                        if (invoice.IsConsolidated)
                        {
                            ComposeConsolidatedContent(content, invoice, sellerProfile, consolidatedOrders, consolidatedGroups, settlement);
                        }
                        else if (isReceipt)
                        {
                            content.PaddingTop(8).Column(column =>
                            {
                                column.Spacing(8);
                                column.Item().Element(section => ComposeBuyerBlock(section, invoice, invoice.Order!));
                                column.Item().Text($"Payment received: {FormatRupees(invoice.Amount)}").Bold();
                                column.Item().Text($"Payment method: {invoice.PaymentMethod}");
                                if (!string.IsNullOrWhiteSpace(invoice.ReferenceNumber))
                                    column.Item().Text($"Reference: {invoice.ReferenceNumber}");
                            });
                        }
                        else
                        {
                            ComposeContent(content, invoice, sellerProfile, rows, settlement);
                        }
                    });
                    page.Footer().AlignCenter().Text(text =>
                    {
                        text.Span("Page ");
                        text.CurrentPageNumber();
                        text.Span(" of ");
                        text.TotalPages();
                    });
                });
            }).GeneratePdf();

            return new InvoicePdfResult
            {
                Content = pdf,
                InvoiceNumber = invoice.InvoiceNumber,
                SellerProfileId = sellerProfile.Id,
                SellerBusinessName = sellerProfile.BusinessName,
                FileName = $"FreshMooz-{(isReceipt ? "Receipt" : "Invoice")}-{SafeFileName(invoice.InvoiceNumber)}.pdf"
            };
        }

        internal static IReadOnlyList<InvoicePdfLine> BuildRows(Order order)
        {
            if (order.Items.Count > 0)
            {
                return order.Items
                    .OrderBy(item => item.Id)
                    .Select(item =>
                    {
                        var gross = item.UnitPrice * item.Quantity;
                        var discount = item.DiscountAmount ?? 0m;
                        return new InvoicePdfLine(
                            string.IsNullOrWhiteSpace(item.ProductName) ? $"Product #{item.ProductId}" : item.ProductName,
                            item.HsnCode,
                            item.GstRate,
                            item.TaxableAmount,
                            item.CgstAmount,
                            item.SgstAmount,
                            item.IgstAmount,
                            item.Quantity,
                            item.Unit.ToString(),
                            item.UnitPrice,
                            item.LineTotal > 0 ? item.LineTotal : Math.Max(gross - discount, 0m), discount);
                    })
                    .Concat(DeliveryRows(order))
                    .ToList();
            }

            return new[]
            {
                new InvoicePdfLine(
                    order.Product?.Name ?? order.ProductName ?? $"Product #{order.ProductId}",
                    null,
                    0m,
                    0m,
                    0m,
                    0m,
                    0m,
                    order.Quantity,
                    order.Product?.Unit.ToString(),
                    order.UnitPrice,
                    order.TotalAmount)
            };
        }

        private static IEnumerable<InvoicePdfLine> DeliveryRows(Order order)
        {
            var delivery = DeliveryPinSettings.FromOrder(order);
            if (delivery == null) yield break;
            foreach (var line in delivery.TaxLines)
                yield return new InvoicePdfLine($"Delivery ({line.GstRate:0.##}% GST)", line.SacCode,
                    line.GstRate, line.TaxableAmount, line.CgstAmount, line.SgstAmount, line.IgstAmount,
                    1m, "Service", line.Amount, line.Amount);
        }

        internal static IReadOnlyList<ConsolidatedInvoiceOrderGroup> BuildConsolidatedGroups(IEnumerable<Order> orders)
        {
            return orders
                .OrderBy(order => order.OrderDate)
                .ThenBy(order => order.Id)
                .Select(order => new ConsolidatedInvoiceOrderGroup(
                    order.OrderNumber,
                    order.OrderDate,
                    order.ShippingState,
                    order.Items
                        .OrderBy(item => item.Id)
                        .Select(item => new InvoicePdfLine(
                            string.IsNullOrWhiteSpace(item.ProductName) ? $"Product #{item.ProductId}" : item.ProductName,
                            item.HsnCode,
                            item.GstRate,
                            item.TaxableAmount,
                            item.CgstAmount,
                            item.SgstAmount,
                            item.IgstAmount,
                            item.Quantity,
                            item.Unit.ToString(),
                            item.UnitPrice,
                            item.LineTotal, item.DiscountAmount ?? 0m))
                        .Concat(DeliveryRows(order))
                        .ToList()))
                .ToList();
        }

        private static void ComposeHeader(IContainer container, Invoice invoice, SellerProfile sellerProfile, bool isReceipt)
        {
            container.Column(column =>
            {
                column.Item().AlignRight().Text("Original Copy").FontSize(9).SemiBold();
                column.Item().Border(1).BorderColor(BorderColor).Background(PaleGreen).Padding(10).Row(row =>
                {
                    row.RelativeItem().Column(left =>
                    {
                        left.Item().Text(sellerProfile.BusinessName).FontSize(20).Bold().FontColor(BrandGreen);
                        ComposeWrappedText(left, sellerProfile.Address, 8);
                        left.Item().Text($"Seller GSTIN: {FormatOptional(sellerProfile.Gstin)}").FontSize(8);
                    });

                    row.ConstantItem(170).Column(right =>
                    {
                        right.Item().Text(isReceipt ? "PAYMENT RECEIPT" : "TAX INVOICE").FontSize(15).Bold().FontColor(BrandGreen);
                        right.Item().Text($"{(isReceipt ? "Receipt" : "Invoice")} #: {invoice.InvoiceNumber}").FontSize(9).SemiBold();
                        right.Item().Text($"Date: {invoice.InvoiceDate:dd MMM yyyy}").FontSize(9);
                        right.Item().Text($"Order #: {invoice.Order?.OrderNumber ?? invoice.OrderId.ToString()}").FontSize(9);
                    });
                });
            });
        }

        private static void ComposeConsolidatedHeader(IContainer container, Invoice invoice, SellerProfile sellerProfile)
        {
            container.Column(column =>
            {
                column.Item().AlignRight().Text("Original Copy").FontSize(9).SemiBold();
                column.Item().Border(1).BorderColor(BorderColor).Background(PaleGreen).Padding(10).Row(row =>
                {
                    row.RelativeItem().Column(left =>
                    {
                        left.Item().Text(sellerProfile.BusinessName).FontSize(20).Bold().FontColor(BrandGreen);
                        ComposeWrappedText(left, sellerProfile.Address, 8);
                        left.Item().Text($"Seller GSTIN: {FormatOptional(sellerProfile.Gstin)}").FontSize(8);
                    });

                    row.ConstantItem(190).Column(right =>
                    {
                        right.Item().Text("CONSOLIDATED TAX INVOICE").FontSize(13).Bold().FontColor(BrandGreen);
                        right.Item().Text($"Invoice #: {invoice.InvoiceNumber}").FontSize(9).SemiBold();
                        right.Item().Text($"Invoice Date: {invoice.InvoiceDate:dd MMM yyyy}").FontSize(9);
                        if (invoice.BillingPeriodStart.HasValue && invoice.BillingPeriodEnd.HasValue)
                        {
                            right.Item().Text($"Billing Period: {invoice.BillingPeriodStart:dd MMM yyyy} - {invoice.BillingPeriodEnd:dd MMM yyyy}").FontSize(8);
                        }
                    });
                });
            });
        }

        private static void ComposeContent(IContainer container, Invoice invoice, SellerProfile sellerProfile, IReadOnlyList<InvoicePdfLine> rows, InvoiceSettlement settlement)
        {
            var order = invoice.Order!;
            container.PaddingTop(8).Column(column =>
            {
                column.Spacing(8);
                column.Item().Element(section => ComposeBuyerBlock(section, invoice, order));

                column.Item().Element(section => ComposeItemsTable(section, rows));
                column.Item().ExtendVertical().AlignBottom().Element(section => ComposeInvoiceBottomBlock(section, invoice, order, sellerProfile, rows, settlement));
            });
        }

        private static void ComposeConsolidatedContent(
            IContainer container,
            Invoice invoice,
            SellerProfile sellerProfile,
            IReadOnlyList<Order> orders,
            IReadOnlyList<ConsolidatedInvoiceOrderGroup> groups,
            InvoiceSettlement settlement)
        {
            var firstOrder = orders.First();
            var rows = groups.SelectMany(group => group.Rows).ToList();
            var hasGstApplicableLines = HasGstApplicableLines(rows);
            var hasHsnLines = HasHsnLines(rows);
            var hasIgstLines = HasIgstLines(rows);
            container.PaddingTop(8).Column(column =>
            {
                column.Spacing(8);
                column.Item().Element(section => ComposeBuyerBlock(section, invoice, firstOrder));
                foreach (var group in groups)
                {
                    column.Item().Text($"Order {group.OrderNumber} · {group.OrderDate:dd MMM yyyy}")
                        .FontSize(9).Bold().FontColor(BrandGreen);
                    if (!string.IsNullOrWhiteSpace(group.ShippingState))
                        column.Item().Text($"Place of supply: {group.ShippingState}");
                    column.Item().Element(section => ComposeItemsTable(
                        section,
                        group.Rows,
                        hasGstApplicableLines,
                        hasHsnLines,
                        hasIgstLines));
                }

                column.Item().ExtendVertical().AlignBottom().Element(section =>
                    ComposeConsolidatedInvoiceBottomBlock(section, invoice, sellerProfile, rows, settlement));
            });
        }

        private static void ComposeBuyerBlock(IContainer container, Invoice invoice, Order order)
        {
            var client = order.Client;
            var address = FormatAddress(order);
            var buyerDetails = ResolveBuyerDetails(invoice, order);
            container.Border(1).BorderColor(BorderColor).Padding(8).Column(column =>
            {
                column.Item().Text("Buyer").FontSize(8).Bold().FontColor(BrandGreen);
                column.Item().Text(buyerDetails.Name).FontSize(11).Bold();
                if (!string.IsNullOrWhiteSpace(client?.Email))
                {
                    column.Item().Text($"Email: {client.Email}");
                }
                column.Item().Text(string.IsNullOrWhiteSpace(address) ? "Address: Not available" : address);
                if (!invoice.IsConsolidated && !string.IsNullOrWhiteSpace(order.ShippingState))
                    column.Item().Text($"Place of supply: {order.ShippingState}");
                if (!string.IsNullOrWhiteSpace(buyerDetails.Gstin))
                {
                    column.Item().Text($"GSTIN: {buyerDetails.Gstin}");
                }
            });
        }

        internal static InvoiceBuyerDetails ResolveBuyerDetails(Invoice invoice, Order order)
        {
            var snapshotName = string.IsNullOrWhiteSpace(invoice.BuyerBusinessName) ? null : invoice.BuyerBusinessName.Trim();
            var snapshotGstin = string.IsNullOrWhiteSpace(invoice.BuyerGstin) ? null : invoice.BuyerGstin.Trim();

            return new InvoiceBuyerDetails(
                snapshotName ?? order.Client?.CompanyName ?? order.Client?.Name ?? order.ShippingName ?? "Customer",
                snapshotGstin);
        }

        private static void ComposeItemsTable(IContainer container, IReadOnlyList<InvoicePdfLine> rows)
        {
            var hasGstApplicableLines = HasGstApplicableLines(rows);
            var hasHsnLines = HasHsnLines(rows);
            var hasIgstLines = HasIgstLines(rows);
            ComposeItemsTable(container, rows, hasGstApplicableLines, hasHsnLines, hasIgstLines);
        }

        private static void ComposeItemsTable(
            IContainer container,
            IReadOnlyList<InvoicePdfLine> rows,
            bool hasGstApplicableLines,
            bool hasHsnLines,
            bool hasIgstLines)
        {
            container.Border(1).BorderColor(BorderColor).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(24);
                    columns.RelativeColumn(GetDescriptionColumnWidth(hasGstApplicableLines, hasHsnLines));
                    if (hasHsnLines)
                    {
                        columns.ConstantColumn(44);
                    }
                    columns.ConstantColumn(44);
                    columns.ConstantColumn(42);
                    columns.ConstantColumn(54);
                    if (hasGstApplicableLines)
                    {
                        columns.ConstantColumn(54);
                        columns.ConstantColumn(40);
                        columns.ConstantColumn(40);
                        if (hasIgstLines)
                        {
                            columns.ConstantColumn(40);
                        }
                    }
                    columns.ConstantColumn(58);
                });

                table.Header(header =>
                {
                    HeaderCell(header.Cell(), "#");
                    HeaderCell(header.Cell(), "Description");
                    if (hasHsnLines)
                    {
                        HeaderCell(header.Cell(), "HSN/SAC");
                    }
                    HeaderCell(header.Cell(), "Qty");
                    HeaderCell(header.Cell(), "Unit");
                    HeaderCell(header.Cell(), "Rate");
                    if (hasGstApplicableLines)
                    {
                        HeaderCell(header.Cell(), "Taxable");
                        HeaderCell(header.Cell(), "CGST");
                        HeaderCell(header.Cell(), "SGST");
                        if (hasIgstLines)
                        {
                            HeaderCell(header.Cell(), "IGST");
                        }
                    }
                    HeaderCell(header.Cell(), "Total");
                });

                for (var i = 0; i < rows.Count; i++)
                {
                    var line = rows[i];
                    BodyCell(table.Cell(), (i + 1).ToString());
                    BodyCell(table.Cell(), line.Discount > 0
                        ? $"{line.Description}\nDiscount: {FormatMoney(line.Discount)}" : line.Description);
                    if (hasHsnLines)
                    {
                        BodyCell(table.Cell(), string.IsNullOrWhiteSpace(line.HsnCode) ? "-" : line.HsnCode);
                    }
                    BodyCell(table.Cell(), FormatQuantity(line.Quantity));
                    BodyCell(table.Cell(), line.Unit ?? "-");
                    BodyCell(table.Cell(), FormatMoney(line.UnitPrice));
                    if (hasGstApplicableLines)
                    {
                        if (line.GstRate > 0)
                        {
                            BodyCell(table.Cell(), FormatMoney(line.TaxableAmount));
                            BodyCell(table.Cell(), FormatMoney(line.CgstAmount));
                            BodyCell(table.Cell(), FormatMoney(line.SgstAmount));
                            if (hasIgstLines)
                            {
                                BodyCell(table.Cell(), FormatMoney(line.IgstAmount));
                            }
                        }
                        else
                        {
                            BodyCell(table.Cell(), "Nil");
                            BodyCell(table.Cell(), FormatMoney(0m));
                            BodyCell(table.Cell(), FormatMoney(0m));
                            if (hasIgstLines)
                            {
                                BodyCell(table.Cell(), FormatMoney(0m));
                            }
                        }
                    }
                    BodyCell(table.Cell(), FormatMoney(line.Total));
                }
            });
        }

        private static void ComposePaymentFooterBlock(IContainer container, Invoice invoice, InvoiceStatus paymentStatus, SellerProfile sellerProfile, InvoiceSettlement settlement)
        {
            container.PaddingTop(8).Border(1).BorderColor(BorderColor).Padding(8).Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(left =>
                    {
                        left.Item().Text("Payment Details").FontSize(10).Bold().FontColor(BrandGreen);
                        left.Item().Text($"Payment Status: {paymentStatus}");
                        if (settlement.CreditApplied > 0)
                        {
                            left.Item().Text($"Credit Applied: {FormatRupees(settlement.CreditApplied)}");
                        }
                        if (settlement.PaymentReceived > 0)
                        {
                            left.Item().Text($"Payment Received: {FormatRupees(settlement.PaymentReceived)}");
                            if (settlement.PaymentMethod.HasValue)
                            {
                                left.Item().Text($"Payment Method: {settlement.PaymentMethod.Value}");
                            }
                            if (!string.IsNullOrWhiteSpace(invoice.ReferenceNumber))
                            {
                                left.Item().Text($"Reference: {invoice.ReferenceNumber}");
                            }
                        }
                        if (settlement.RazorpayRefundedAmount > 0)
                            left.Item().Text($"Razorpay refunds: {FormatRupees(settlement.RazorpayRefundedAmount)}");
                        left.Item().Text($"Balance Due: {FormatRupees(settlement.BalanceDue)}");

                        left.Item().PaddingTop(6).Text("Bank Details").FontSize(9).Bold().FontColor(BrandGreen);
                        left.Item().Text($"Account Name: {FormatOptional(sellerProfile.AccountName)}");
                        left.Item().Text($"Bank: {FormatOptional(sellerProfile.BankName)}");
                        left.Item().Text($"Account Number: {FormatOptional(sellerProfile.AccountNumber)}");
                        left.Item().Text($"IFSC: {FormatOptional(sellerProfile.IfscCode)}");
                    });

                    var upiQr = LoadUpiQrCode();
                    if (paymentStatus != InvoiceStatus.Paid && settlement.BalanceDue > 0 && upiQr.Length > 0)
                    {
                        row.ConstantItem(112).AlignTop().Column(right =>
                        {
                            right.Item().AlignCenter().Text("For UPI Payment").FontSize(8).SemiBold().FontColor(BrandGreen);
                            right.Item().PaddingTop(4).Width(96).Height(96).AlignCenter().Image(upiQr).FitArea();
                            right.Item().PaddingTop(4).AlignCenter().Text($"Amount Due: {FormatRupees(settlement.BalanceDue)}").FontSize(8).Bold().FontColor(BrandGreen);
                        });
                    }
                });

                column.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                if (!string.IsNullOrWhiteSpace(invoice.Notes))
                {
                    column.Item().PaddingTop(6).Text("Notes").FontSize(9).Bold().FontColor(BrandGreen);
                    column.Item().Text(invoice.Notes);
                }
                column.Item().PaddingTop(12).AlignRight().Width(160).AlignCenter().Text(FormatOptional(sellerProfile.AuthorizedSignatory, "Authorized Signatory")).FontSize(9).SemiBold();
            });
        }

        private static void ComposeInvoiceBottomBlock(IContainer container, Invoice invoice, Order order, SellerProfile sellerProfile, IReadOnlyList<InvoicePdfLine> rows, InvoiceSettlement settlement)
        {
            container.Column(column =>
            {
                column.Spacing(0);
                column.Item().Element(section => ComposeTotalsBlock(section, order, rows));
                column.Item().Element(section => ComposePaymentFooterBlock(section, invoice, order.InvoiceStatus, sellerProfile, settlement));
            });
        }

        private static void ComposeConsolidatedInvoiceBottomBlock(
            IContainer container,
            Invoice invoice,
            SellerProfile sellerProfile,
            IReadOnlyList<InvoicePdfLine> rows,
            InvoiceSettlement settlement)
        {
            container.Column(column =>
            {
                column.Spacing(0);
                column.Item().Element(section => ComposeTotalsBlock(section, invoice.Amount, rows));
                column.Item().Element(section => ComposePaymentFooterBlock(section, invoice, invoice.Status, sellerProfile, settlement));
            });
        }

        private static void ComposeTotalsBlock(IContainer container, Order order, IReadOnlyList<InvoicePdfLine> rows)
        {
            ComposeTotalsBlock(container, order.TotalAmount, rows);
        }

        private static void ComposeTotalsBlock(IContainer container, decimal totalPayableAmount, IReadOnlyList<InvoicePdfLine> rows)
        {
            var hasGstApplicableLines = HasGstApplicableLines(rows);
            var hasIgstLines = HasIgstLines(rows);
            container.Border(1).BorderColor(BorderColor).Padding(8).Column(column =>
            {
                column.Item().Text("Tax Summary").FontSize(10).Bold().FontColor(BrandGreen);
                if (hasGstApplicableLines)
                {
                    TotalRow(column, "Total Amount Before Tax", FormatMoney(rows.Sum(row => row.TaxableAmount)));
                    TotalRow(column, "CGST", FormatMoney(rows.Sum(row => row.CgstAmount)));
                    TotalRow(column, "SGST", FormatMoney(rows.Sum(row => row.SgstAmount)));
                    if (hasIgstLines)
                    {
                        TotalRow(column, "IGST", FormatMoney(rows.Sum(row => row.IgstAmount)));
                    }
                    column.Item().PaddingTop(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                }
                TotalRow(column, "Total Payable Amount", FormatRupees(totalPayableAmount), true);
            });
        }

        private static void HeaderCell(IContainer container, string text)
        {
            container.Background(PaleGreen).BorderRight(1).BorderBottom(1).BorderColor(BorderColor).PaddingVertical(5).PaddingHorizontal(4).Text(text).FontSize(8).Bold();
        }

        private static void BodyCell(IContainer container, string text)
        {
            container.BorderRight(1).BorderBottom(1).BorderColor(BorderColor).PaddingVertical(5).PaddingHorizontal(4).Text(text).FontSize(8);
        }

        private static void TotalRow(ColumnDescriptor column, string label, string value, bool bold = false)
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text(label).FontSize(8);
                var text = row.ConstantItem(90).AlignRight().Text(value).FontSize(8);
                if (bold)
                {
                    text.Bold();
                }
            });
        }

        private static void ComposeWrappedText(ColumnDescriptor column, string? value, float fontSize)
        {
            foreach (var line in WrapCommaSeparatedText(value))
            {
                column.Item().Text(line).FontSize(fontSize);
            }
        }

        internal static IReadOnlyList<string> WrapCommaSeparatedText(string? value, int targetLineLength = 28)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return new[] { "Not configured" };
            }

            var parts = value
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .ToArray();

            if (parts.Length <= 1)
            {
                return new[] { value.Trim() };
            }

            var lines = new List<string>();
            var current = parts[0];
            var partsInCurrentLine = 1;

            for (var i = 1; i < parts.Length; i++)
            {
                var candidate = $"{current}, {parts[i]}";
                if (partsInCurrentLine < 2 && candidate.Length <= targetLineLength)
                {
                    current = candidate;
                    partsInCurrentLine++;
                    continue;
                }

                lines.Add($"{current},");
                current = parts[i];
                partsInCurrentLine = 1;
            }

            lines.Add(current);
            return lines;
        }

        internal static bool ShouldShowUpiQr(Invoice invoice, Order order)
        {
            var settlement = GetSettlement(order);
            return order.InvoiceStatus != InvoiceStatus.Paid && settlement.BalanceDue > 0;
        }

        internal static InvoiceSettlement GetSettlement(Order order)
        {
            return new InvoiceSettlement(
                order.TotalAmount,
                order.AppliedCreditAmount,
                order.AmountPaid,
                order.Status == OrderStatus.Cancelled ? 0m : Math.Max(order.TotalAmount - order.AppliedCreditAmount - order.AmountPaid, 0m),
                null,
                0);
        }

        private async Task<InvoiceSettlement> GetPresentationSettlementAsync(int tenantId, Invoice invoice, Order order)
        {
            var allocations = await _context.InvoicePaymentAllocations
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId
                    && a.TargetInvoice != null
                    && a.TargetInvoice.OrderId == order.Id)
                .Select(a => new
                {
                    a.Id,
                    a.Amount,
                    a.SourceClientAccountTransactionId,
                    a.SourcePaymentInvoiceId,
                    PaymentMethod = a.SourcePaymentInvoice != null ? (PaymentMethod?)a.SourcePaymentInvoice.PaymentMethod : null,
                    a.EffectiveDate,
                    a.CreatedUtc
                })
                .ToListAsync();
            var adjustmentAmounts = await _context.OrderAdjustments
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId && a.OrderId == order.Id)
                .Select(a => a.Amount)
                .ToListAsync();
            var totalPayable = Math.Max(order.TotalAmount - adjustmentAmounts.Sum(), 0m);
            var creditApplied = allocations
                .Where(a => a.SourceClientAccountTransactionId.HasValue)
                .Sum(a => a.Amount);
            var paymentReceived = allocations
                .Where(a => a.SourcePaymentInvoiceId.HasValue)
                .Sum(a => a.Amount);
            var authoritativeSettlement = order.AmountPaid + order.AppliedCreditAmount;
            var coverageMatches = decimal.Round(creditApplied + paymentReceived, 2, MidpointRounding.AwayFromZero)
                == decimal.Round(authoritativeSettlement, 2, MidpointRounding.AwayFromZero);

            if (!coverageMatches)
            {
                creditApplied = order.AppliedCreditAmount;
                paymentReceived = order.AmountPaid;
            }

            var paymentMethod = allocations
                .Where(a => a.SourcePaymentInvoiceId.HasValue)
                .OrderByDescending(a => a.EffectiveDate)
                .ThenByDescending(a => a.CreatedUtc)
                .ThenByDescending(a => a.Id)
                .Select(a => a.PaymentMethod)
                .FirstOrDefault();
            if (paymentReceived <= 0m)
            {
                paymentMethod = null;
            }

            return new InvoiceSettlement(
                totalPayable,
                creditApplied,
                paymentReceived,
                order.Status == OrderStatus.Cancelled ? 0m : Math.Max(totalPayable - creditApplied - paymentReceived, 0m),
                paymentMethod,
                allocations.Count(a => a.SourcePaymentInvoiceId.HasValue));
        }

        internal async Task<InvoiceSettlement> GetConsolidatedPresentationSettlementAsync(int tenantId, Invoice invoice)
        {
            var allocations = await FinancialWrite.ConsolidatedAllocations(_context, tenantId, [invoice.Id])
                .Select(row => row.Allocation)
                .Select(allocation => new
                {
                    allocation.Id,
                    allocation.Amount,
                    allocation.SourceClientAccountTransactionId,
                    allocation.SourcePaymentInvoiceId,
                    allocation.EffectiveDate,
                    allocation.CreatedUtc
                })
                .ToListAsync();

            var creditApplied = allocations
                .Where(allocation => allocation.SourceClientAccountTransactionId.HasValue)
                .Sum(allocation => allocation.Amount);
            var paymentReceived = allocations
                .Where(allocation => allocation.SourcePaymentInvoiceId.HasValue)
                .Sum(allocation => allocation.Amount);
            var latestPaymentId = allocations
                .Where(allocation => allocation.SourcePaymentInvoiceId.HasValue)
                .OrderByDescending(allocation => allocation.EffectiveDate)
                .ThenByDescending(allocation => allocation.CreatedUtc)
                .ThenByDescending(allocation => allocation.Id)
                .Select(allocation => allocation.SourcePaymentInvoiceId)
                .FirstOrDefault();
            var paymentMethod = latestPaymentId is int paymentId
                ? await _context.Invoices.Where(source => source.TenantId == tenantId && source.Id == paymentId)
                    .Select(source => (PaymentMethod?)source.PaymentMethod).SingleOrDefaultAsync()
                : null;

            return new InvoiceSettlement(
                invoice.Amount,
                creditApplied,
                paymentReceived,
                Math.Max(invoice.Amount - creditApplied - paymentReceived, 0m),
                paymentMethod,
                allocations.Count(allocation => allocation.SourcePaymentInvoiceId.HasValue));
        }

        private static bool HasGstApplicableLines(IReadOnlyList<InvoicePdfLine> rows)
        {
            return rows.Any(row => row.GstRate > 0);
        }

        private static bool HasHsnLines(IReadOnlyList<InvoicePdfLine> rows)
        {
            return rows.Any(row => !string.IsNullOrWhiteSpace(row.HsnCode));
        }

        private static bool HasIgstLines(IReadOnlyList<InvoicePdfLine> rows)
        {
            return rows.Any(row => row.IgstAmount > 0);
        }

        private static float GetDescriptionColumnWidth(bool hasGstApplicableLines, bool hasHsnLines)
        {
            if (hasGstApplicableLines && hasHsnLines)
            {
                return 2.8f;
            }

            if (hasGstApplicableLines)
            {
                return 3.2f;
            }

            return hasHsnLines ? 3.8f : 4.4f;
        }

        private static byte[] LoadUpiQrCode()
        {
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, UpiQrAssetRelativePath),
                Path.Combine(Directory.GetCurrentDirectory(), "backend", "SmartSofto.Commerce.Infrastructure", UpiQrAssetRelativePath)
            };

            var assetPath = candidates.FirstOrDefault(File.Exists);
            return assetPath == null ? Array.Empty<byte>() : File.ReadAllBytes(assetPath);
        }

        private static string FormatAddress(Order order)
        {
            var parts = new[]
            {
                order.ShippingAddressLine1,
                order.ShippingAddressLine2,
                order.ShippingCity,
                order.ShippingState,
                order.ShippingPostalCode,
                order.ShippingCountry
            };

            return string.Join(", ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
        }

        private static string FormatMoney(decimal value)
        {
            return value.ToString("N2", CultureInfo.GetCultureInfo("en-IN"));
        }

        private static string FormatRupees(decimal value)
        {
            return $"₹{FormatMoney(value)}";
        }

        private static string FormatQuantity(decimal value)
        {
            return value % 1 == 0 ? value.ToString("N0") : value.ToString("N3");
        }

        private static string SafeFileName(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var clean = new string(value.Select(ch => invalid.Contains(ch) ? '-' : ch).ToArray());
            return string.IsNullOrWhiteSpace(clean) ? "Invoice" : clean;
        }

        private static string FormatOptional(string? value, string fallback = "Not configured")
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }

        internal sealed record InvoicePdfLine(
            string Description,
            string? HsnCode,
            decimal GstRate,
            decimal TaxableAmount,
            decimal CgstAmount,
            decimal SgstAmount,
            decimal IgstAmount,
            decimal Quantity,
            string? Unit,
            decimal UnitPrice,
            decimal Total,
            decimal Discount = 0);

        internal sealed record ConsolidatedInvoiceOrderGroup(
            string OrderNumber,
            DateTime OrderDate,
            string? ShippingState,
            IReadOnlyList<InvoicePdfLine> Rows);

        internal sealed record InvoiceSettlement(
            decimal TotalPayableAmount,
            decimal CreditApplied,
            decimal PaymentReceived,
            decimal BalanceDue,
            PaymentMethod? PaymentMethod,
            int ExplicitPaymentAllocationCount,
            decimal RazorpayRefundedAmount = 0m);
    }
}
