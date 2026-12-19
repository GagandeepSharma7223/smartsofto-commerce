using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Infrastructure.Tests
{
    public class InvoicePdfServiceTests
    {
        [Fact]
        public async Task SellerProfile_Persists_With_AdminUser_Relationship()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            var admin = CreateAdminUser("admin-1", "admin@example.com");
            var sellerProfile = CreateSellerProfile(1, admin.Id, "Standard Paneer Gurugram");

            fixture.Context.Users.Add(admin);
            fixture.Context.SellerProfiles.Add(sellerProfile);
            await fixture.Context.SaveChangesAsync();

            var saved = await fixture.Context.SellerProfiles.SingleAsync(profile => profile.AdminUserId == admin.Id);

            Assert.Equal("Standard Paneer Gurugram", saved.BusinessName);
            Assert.Equal("06DBRPS5510N1ZZ", saved.Gstin);
            Assert.Equal(admin.Id, saved.AdminUserId);
            Assert.Equal(1, saved.TenantId);
        }

        [Fact]
        public async Task GenerateInvoicePdfAsync_Returns_NonEmpty_Pdf_With_Database_Seller_Data()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            var sellerProfile = await SeedInvoiceAsync(fixture.Context, sellerProfileId: 1, businessName: "Standard Paneer Gurugram");
            var service = new InvoicePdfService(fixture.Context);

            var result = await service.GenerateInvoicePdfAsync(1, 1);

            Assert.NotNull(result);
            Assert.Equal("application/pdf", result.ContentType);
            Assert.Equal("FreshMooz-Invoice-INV0001.pdf", result.FileName);
            Assert.Equal(sellerProfile.Id, result.SellerProfileId);
            Assert.Equal("Standard Paneer Gurugram", result.SellerBusinessName);
            Assert.NotEmpty(result.Content);
            Assert.Equal("%PDF"u8.ToArray(), result.Content.Take(4).ToArray());
            var previewDirectory = Environment.GetEnvironmentVariable("FRESHMOOZ_INVOICE_PREVIEW_DIR");
            if (!string.IsNullOrWhiteSpace(previewDirectory))
            {
                sellerProfile.BusinessName = "FreshMooz Demo Dairy (fictional)";
                sellerProfile.Gstin = "FICTIONAL GSTIN";
                sellerProfile.Address = "Example Warehouse, Gurugram, Haryana";
                sellerProfile.AccountNumber = "0000000000";
                sellerProfile.IfscCode = "DEMO0000000";
                var line = await fixture.Context.OrderItems.SingleAsync();
                line.HsnCode = "0405";
                line.GstRate = 5m;
                line.LineTotal = 900m;
                line.TaxableAmount = 857.14m;
                line.IgstAmount = 42.86m;
                await fixture.Context.SaveChangesAsync();
                var preview = await service.GenerateInvoicePdfAsync(1, 1);
                Assert.NotNull(preview);
                Directory.CreateDirectory(previewDirectory);
                await File.WriteAllBytesAsync(Path.Combine(previewDirectory, "fictional-order-invoice.pdf"), preview.Content);
                var order = await fixture.Context.Orders.SingleAsync();
                order.InvoiceStatus = InvoiceStatus.Unpaid;
                await fixture.Context.SaveChangesAsync();
                var receipt = await new InvoiceService(fixture.Context).CreateInvoiceAsync(1, new Invoice
                {
                    OrderId = order.Id, PaymentMethod = PaymentMethod.UPI, Amount = 900m, ReferenceNumber = "DEMO-ONLY"
                }, null);
                var receiptPdf = await service.GenerateInvoicePdfAsync(1, receipt.Id);
                Assert.NotNull(receiptPdf);
                await File.WriteAllBytesAsync(Path.Combine(previewDirectory, "fictional-payment-receipt.pdf"), receiptPdf.Content);
            }
        }

        [Fact]
        public async Task AllocatedPaymentRendersAsReceiptAndOriginalInvoiceRemainsDownloadable()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            var seller = await SeedInvoiceAsync(fixture.Context, sellerProfileId: 1, businessName: "FreshMooz Demo Dairy");
            var root = await fixture.Context.Invoices.SingleAsync();
            var client = await fixture.Context.Clients.SingleAsync();
            root.IssuedPartiesJson = InvoicePdfService.SnapshotParties(seller, client);
            seller.BusinessName = "Changed after issue";
            client.Name = "Changed buyer";
            var order = await fixture.Context.Orders.SingleAsync();
            order.InvoiceStatus = InvoiceStatus.Unpaid;
            await fixture.Context.SaveChangesAsync();
            var receipt = await new InvoiceService(fixture.Context).CreateInvoiceAsync(1, new Invoice
            {
                OrderId = order.Id, PaymentMethod = PaymentMethod.UPI, Amount = 123.45m, ReferenceNumber = "FIXTURE"
            }, null);
            var service = new InvoicePdfService(fixture.Context);
            var original = await service.GenerateInvoicePdfAsync(1, 1);
            var payment = await service.GenerateInvoicePdfAsync(1, receipt.Id);
            Assert.Equal("FreshMooz Demo Dairy", original?.SellerBusinessName);
            Assert.Equal("FreshMooz Demo Dairy", payment?.SellerBusinessName);
            Assert.Equal("FreshMooz Buyer", InvoicePdfService.ResolveBuyerDetails(root, order).Name);
            Assert.False(receipt.IsBillingDocument);
            receipt.IsBillingDocument = true; // Historical receipts could also have the billing flag.
            receipt.CreatedAt = root.CreatedAt.AddDays(-2);
            await fixture.Context.SaveChangesAsync();
            var invoices = new InvoiceService(fixture.Context);
            Assert.Equal(root.Id, Assert.Single(await invoices.GetInvoicesForOrderAsync(1, order.Id, null, true)).Id);
            Assert.Equal(root.Id, Assert.Single(await invoices.GetInvoicesAsync(1, null, true)).Id);
            Assert.Equal("FreshMooz-Invoice-INV0001.pdf", original?.FileName);
            Assert.Equal($"FreshMooz-Receipt-{receipt.InvoiceNumber}.pdf", payment?.FileName);
            Assert.Null(await service.GenerateInvoicePdfAsync(2, receipt.Id));
        }

        [Fact]
        public async Task GenerateInvoicePdfAsync_Resolves_Invoice_SellerProfile()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            var adminOne = CreateAdminUser("admin-1", "admin1@example.com");
            var adminTwo = CreateAdminUser("admin-2", "admin2@example.com");
            var wrongSeller = CreateSellerProfile(1, adminOne.Id, "Wrong Seller");
            var invoiceSeller = CreateSellerProfile(2, adminTwo.Id, "Standard Paneer Gurugram");

            fixture.Context.Users.AddRange(adminOne, adminTwo);
            fixture.Context.SellerProfiles.AddRange(wrongSeller, invoiceSeller);
            await SeedInvoiceCoreAsync(fixture.Context, invoiceSeller.Id);

            var service = new InvoicePdfService(fixture.Context);

            var result = await service.GenerateInvoicePdfAsync(1, 1);

            Assert.NotNull(result);
            Assert.Equal(invoiceSeller.Id, result.SellerProfileId);
            Assert.Equal("Standard Paneer Gurugram", result.SellerBusinessName);
        }

        [Fact]
        public async Task GenerateInvoicePdfAsync_MissingSellerProfile_Throws_ClearError()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            await SeedInvoiceCoreAsync(fixture.Context, sellerProfileId: null);
            var service = new InvoicePdfService(fixture.Context);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.GenerateInvoicePdfAsync(1, 1));

            Assert.Equal("Seller profile is not configured for invoice PDF generation.", ex.Message);
        }

        [Fact]
        public async Task CreateInvoiceAsync_Snapshots_Buyer_Gst_Details()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            await SeedOrderCoreAsync(fixture.Context, companyName: "Buyer Foods Pvt Ltd", gstin: "29ABCDE1234F1Z5");
            var service = new InvoiceService(fixture.Context);

            var invoice = await service.CreateInvoiceAsync(1, new Invoice
            {
                OrderId = 1,
                Amount = 100,
                PaymentMethod = PaymentMethod.UPI
            }, userId: null);

            Assert.Equal("Buyer Foods Pvt Ltd", invoice.BuyerBusinessName);
            Assert.Equal("29ABCDE1234F1Z5", invoice.BuyerGstin);
        }

        [Fact]
        public async Task CreateInvoiceAsync_Preserves_Historical_Buyer_Gst_Snapshot()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            await SeedOrderCoreAsync(fixture.Context, companyName: "Buyer Foods Pvt Ltd", gstin: "29ABCDE1234F1Z5");
            var service = new InvoiceService(fixture.Context);

            var invoice = await service.CreateInvoiceAsync(1, new Invoice
            {
                OrderId = 1,
                Amount = 100,
                PaymentMethod = PaymentMethod.UPI
            }, userId: null);

            var client = await fixture.Context.Clients.SingleAsync(c => c.Id == 1);
            client.CompanyName = "Changed Buyer Ltd";
            client.Gstin = "27ABCDE1234F1Z2";
            await fixture.Context.SaveChangesAsync();

            var savedInvoice = await fixture.Context.Invoices.SingleAsync(i => i.Id == invoice.Id);

            Assert.Equal("Buyer Foods Pvt Ltd", savedInvoice.BuyerBusinessName);
            Assert.Equal("29ABCDE1234F1Z5", savedInvoice.BuyerGstin);
        }

        [Fact]
        public void ResolveBuyerDetails_Uses_Invoice_Snapshot_For_B2B()
        {
            var invoice = new Invoice
            {
                BuyerBusinessName = "Snapshot Buyer Pvt Ltd",
                BuyerGstin = "29ABCDE1234F1Z5"
            };
            var order = new Order
            {
                ShippingName = "Shipping Name",
                Client = new Client
                {
                    Name = "Current Client",
                    CompanyName = "Current Company",
                    Gstin = "27ABCDE1234F1Z2"
                }
            };

            var buyer = InvoicePdfService.ResolveBuyerDetails(invoice, order);

            Assert.Equal("Snapshot Buyer Pvt Ltd", buyer.Name);
            Assert.Equal("29ABCDE1234F1Z5", buyer.Gstin);
        }

        [Fact]
        public void ResolveBuyerDetails_Does_Not_Return_Empty_Gstin_For_B2C()
        {
            var invoice = new Invoice();
            var order = new Order
            {
                ShippingName = "B2C Buyer",
                Client = new Client { Name = "B2C Buyer" }
            };

            var buyer = InvoicePdfService.ResolveBuyerDetails(invoice, order);

            Assert.Equal("B2C Buyer", buyer.Name);
            Assert.Null(buyer.Gstin);
        }

        [Fact]
        public void WrapCommaSeparatedText_Breaks_Long_Seller_Address_Into_Readable_Lines()
        {
            var lines = InvoicePdfService.WrapCommaSeparatedText("HOUSE NO 3, MOHYAL COLONY, DPS Gurgaon Infant Wing, Sector 40, Gurugram, Haryana, 122001");

            Assert.Equal(new[]
            {
                "HOUSE NO 3, MOHYAL COLONY,",
                "DPS Gurgaon Infant Wing,",
                "Sector 40, Gurugram,",
                "Haryana, 122001"
            }, lines);
        }

        [Fact]
        public void ShouldShowUpiQr_Returns_True_For_Outstanding_Unpaid_Invoice()
        {
            var invoice = new Invoice
            {
                Status = InvoiceStatus.Unpaid
            };
            var order = new Order
            {
                TotalAmount = 100,
                AmountPaid = 25,
                AppliedCreditAmount = 0,
                InvoiceStatus = InvoiceStatus.PartiallyPaid
            };

            Assert.True(InvoicePdfService.ShouldShowUpiQr(invoice, order));
        }

        [Fact]
        public void Settlement_UsesFullSaleTotal_AndPersistedCreditPaymentBalance()
        {
            var order = new Order
            {
                TotalAmount = 300m,
                AppliedCreditAmount = 220m,
                AmountPaid = 0m,
                InvoiceStatus = InvoiceStatus.PartiallyPaid
            };

            var settlement = InvoicePdfService.GetSettlement(order);

            Assert.Equal(300m, settlement.TotalPayableAmount);
            Assert.Equal(220m, settlement.CreditApplied);
            Assert.Equal(0m, settlement.PaymentReceived);
            Assert.Equal(80m, settlement.BalanceDue);
        }

        [Fact]
        public void ShouldShowUpiQr_UsesOutstandingOrderBalance_WhenPaymentRecordIsPaid()
        {
            var invoice = new Invoice
            {
                Status = InvoiceStatus.Paid
            };
            var order = new Order
            {
                TotalAmount = 300m,
                AmountPaid = 0m,
                AppliedCreditAmount = 220m,
                InvoiceStatus = InvoiceStatus.PartiallyPaid
            };

            Assert.True(InvoicePdfService.ShouldShowUpiQr(invoice, order));
            Assert.Equal(80m, InvoicePdfService.GetSettlement(order).BalanceDue);
        }

        [Fact]
        public void ShouldShowUpiQr_Returns_False_For_Fully_Paid_Invoice()
        {
            var invoice = new Invoice
            {
                Status = InvoiceStatus.Paid
            };
            var order = new Order
            {
                TotalAmount = 100,
                AmountPaid = 100,
                AppliedCreditAmount = 0,
                InvoiceStatus = InvoiceStatus.Paid
            };

            Assert.False(InvoicePdfService.ShouldShowUpiQr(invoice, order));
        }

        [Fact]
        public async Task BuildRows_Uses_Historical_ProductName_And_Unit_Snapshots()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            await SeedInvoiceAsync(fixture.Context, sellerProfileId: 1, businessName: "Standard Paneer Gurugram");

            var product = await fixture.Context.Products.SingleAsync(item => item.Id == 1);
            product.Name = "Renamed Product";
            product.Unit = Unit.Liter;
            await fixture.Context.SaveChangesAsync();

            var order = await fixture.Context.Orders
                .AsNoTracking()
                .Include(item => item.Items)
                    .ThenInclude(item => item.Product)
                .SingleAsync(item => item.Id == 1);

            var line = InvoicePdfService.BuildRows(order).Single();

            Assert.Equal("Cow Ghee", line.Description);
            Assert.Equal("Piece", line.Unit);
        }

        [Fact]
        public async Task GenerateInvoicePdfAsync_ConsolidatedInvoice_GroupsOrdersAndUsesSnapshotTaxValues()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            await SeedConsolidatedInvoiceAsync(fixture.Context, includeSettlement: false);

            var product = await fixture.Context.Products.SingleAsync();
            product.Name = "Changed current product";
            product.Unit = Unit.Piece;
            product.GstRate = 28m;
            product.HsnCode = "CHANGED";
            await fixture.Context.SaveChangesAsync();

            var orders = await fixture.Context.Orders
                .AsNoTracking()
                .Where(order => order.Id == 1 || order.Id == 2)
                .Include(order => order.Items)
                .OrderBy(order => order.OrderDate)
                .ToListAsync();
            var groups = InvoicePdfService.BuildConsolidatedGroups(orders);
            var result = await new InvoicePdfService(fixture.Context).GenerateInvoicePdfAsync(1, 10);

            Assert.Equal(new[] { "ORD-1", "ORD-2" }, groups.Select(group => group.OrderNumber));
            Assert.Equal(new[] { "Paneer snapshot", "Curd snapshot" }, groups.SelectMany(group => group.Rows).Select(row => row.Description));
            Assert.Equal(new[] { "Kilogram", "Liter" }, groups.SelectMany(group => group.Rows).Select(row => row.Unit));
            Assert.Equal(300m, groups.SelectMany(group => group.Rows).Sum(row => row.TaxableAmount));
            Assert.Equal(9m, groups.SelectMany(group => group.Rows).Sum(row => row.CgstAmount));
            Assert.Equal(9m, groups.SelectMany(group => group.Rows).Sum(row => row.SgstAmount));
            Assert.Equal(18m, groups.SelectMany(group => group.Rows).Sum(row => row.IgstAmount));
            Assert.Equal(336m, groups.SelectMany(group => group.Rows).Sum(row => row.Total));
            Assert.NotNull(result);
            Assert.Equal("%PDF"u8.ToArray(), result.Content.Take(4).ToArray());
        }

        [Fact]
        public async Task ConsolidatedSettlement_ClassifiesCreditAndDirectPaymentAndReturnsBalance()
        {
            await using var fixture = await PdfFixture.CreateAsync();
            await SeedConsolidatedInvoiceAsync(fixture.Context, includeSettlement: true);
            var invoice = await fixture.Context.Invoices.SingleAsync(item => item.Id == 10);
            var service = new InvoicePdfService(fixture.Context);

            var settlement = await service.GetConsolidatedPresentationSettlementAsync(1, invoice);
            var result = await service.GenerateInvoicePdfAsync(1, invoice.Id);

            Assert.Equal(336m, settlement.TotalPayableAmount);
            Assert.Equal(100m, settlement.CreditApplied);
            Assert.Equal(50m, settlement.PaymentReceived);
            Assert.Equal(186m, settlement.BalanceDue);
            Assert.Equal(PaymentMethod.UPI, settlement.PaymentMethod);
            Assert.NotNull(result);
            Assert.NotEmpty(result.Content);
        }

        private static async Task SeedConsolidatedInvoiceAsync(ApplicationDbContext context, bool includeSettlement)
        {
            var today = DateTime.UtcNow.Date;
            var admin = CreateAdminUser("admin-consolidated", "consolidated@example.com");
            var seller = CreateSellerProfile(1, admin.Id, "Standard Paneer Gurugram");
            var client = new Client
            {
                Id = 1,
                Name = "Consolidated Buyer",
                ReferenceName = "Consolidated Buyer",
                CompanyName = "Consolidated Buyer Pvt Ltd",
                Gstin = "29ABCDE1234F1Z5",
                ClientType = "Wholesale",
                TenantId = 1,
                IsActive = true,
                CreatedAt = today
            };
            var product = new Product
            {
                Id = 1,
                Name = "Current product",
                SKU = "CON-1",
                Quantity = 10m,
                Price = 1m,
                CostPrice = 1m,
                Unit = Unit.Kilogram,
                GstRate = 5m,
                HsnCode = "CURRENT",
                TenantId = 1,
                CreatedAt = today
            };
            var firstOrder = CreateConsolidatedPdfOrder(1, "ORD-1", today.AddDays(-2), "Paneer snapshot", Unit.Kilogram, "0406", 100m, 6m, 6m, 0m, 112m);
            var secondOrder = CreateConsolidatedPdfOrder(2, "ORD-2", today.AddDays(-1), "Curd snapshot", Unit.Liter, "0403", 200m, 3m, 3m, 18m, 224m);
            var invoice = new Invoice
            {
                Id = 10,
                InvoiceNumber = "CINV-001",
                ClientId = client.Id,
                IsConsolidated = true,
                IsBillingDocument = true,
                BillingPeriodStart = today.AddDays(-15),
                BillingPeriodEnd = today,
                Amount = 336m,
                PaymentMethod = PaymentMethod.Cash,
                Status = includeSettlement ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Unpaid,
                InvoiceDate = today,
                CreatedAt = today,
                CreatedUtc = today,
                SellerProfileId = seller.Id,
                BuyerBusinessName = client.CompanyName,
                BuyerGstin = client.Gstin,
                TenantId = 1
            };

            context.Users.Add(admin);
            context.SellerProfiles.Add(seller);
            context.Clients.Add(client);
            context.Products.Add(product);
            context.Orders.AddRange(firstOrder, secondOrder);
            context.Invoices.Add(invoice);
            context.ConsolidatedInvoiceOrders.AddRange(
                new ConsolidatedInvoiceOrder { TenantId = 1, InvoiceId = invoice.Id, OrderId = firstOrder.Id },
                new ConsolidatedInvoiceOrder { TenantId = 1, InvoiceId = invoice.Id, OrderId = secondOrder.Id });

            if (includeSettlement)
            {
                var advance = new ClientAccountTransaction
                {
                    Id = 1,
                    ClientId = client.Id,
                    TenantId = 1,
                    Type = ClientAccountTransactionType.AdvanceReceived,
                    Amount = 100m,
                    PaymentMethod = PaymentMethod.Cash,
                    ReferenceType = "Advance",
                    EffectiveDate = today,
                    CreatedUtc = today
                };
                var directPayment = new Invoice
                {
                    Id = 11,
                    InvoiceNumber = "PAY-001",
                    OrderId = firstOrder.Id,
                    Amount = 50m,
                    PaymentMethod = PaymentMethod.UPI,
                    Status = InvoiceStatus.Paid,
                    InvoiceDate = today,
                    CreatedAt = today,
                    CreatedUtc = today,
                    TenantId = 1,
                    IsBillingDocument = false
                };
                context.ClientAccountTransactions.Add(advance);
                context.Invoices.Add(directPayment);
                context.InvoicePaymentAllocations.AddRange(
                    new InvoicePaymentAllocation
                    {
                        TenantId = 1,
                        ClientId = client.Id,
                        TargetInvoiceId = invoice.Id,
                        SourceClientAccountTransactionId = advance.Id,
                        Amount = 100m,
                        EffectiveDate = today,
                        CreatedUtc = today
                    },
                    new InvoicePaymentAllocation
                    {
                        TenantId = 1,
                        ClientId = client.Id,
                        TargetInvoiceId = invoice.Id,
                        SourcePaymentInvoiceId = directPayment.Id,
                        Amount = 50m,
                        EffectiveDate = today,
                        CreatedUtc = today
                    });
            }

            await context.SaveChangesAsync();
        }

        private static Order CreateConsolidatedPdfOrder(
            int id,
            string orderNumber,
            DateTime orderDate,
            string productName,
            Unit unit,
            string hsnCode,
            decimal taxable,
            decimal cgst,
            decimal sgst,
            decimal igst,
            decimal total)
        {
            return new Order
            {
                Id = id,
                OrderNumber = orderNumber,
                OrderDate = orderDate,
                ClientId = 1,
                ProductId = 1,
                Quantity = 1m,
                UnitPrice = taxable,
                TotalAmount = total,
                PaymentMethod = PaymentMethod.Cash,
                InvoiceStatus = InvoiceStatus.Unpaid,
                ShippingName = "Consolidated Buyer",
                ShippingAddressLine1 = "Snapshot Address",
                ShippingCity = "Bengaluru",
                ShippingState = "Karnataka",
                ShippingCountry = "India",
                TenantId = 1,
                CreatedAt = orderDate,
                Items = new List<OrderItem>
                {
                    new()
                    {
                        Id = id,
                        ProductId = 1,
                        ProductName = productName,
                        Unit = unit,
                        Quantity = 1m,
                        UnitPrice = taxable,
                        HsnCode = hsnCode,
                        GstRate = 12m,
                        TaxableAmount = taxable,
                        CgstAmount = cgst,
                        SgstAmount = sgst,
                        IgstAmount = igst,
                        LineTotal = total,
                        TenantId = 1
                    }
                }
            };
        }

        private static async Task<SellerProfile> SeedInvoiceAsync(ApplicationDbContext context, int sellerProfileId, string businessName)
        {
            var admin = CreateAdminUser("admin-1", "admin@example.com");
            var sellerProfile = CreateSellerProfile(sellerProfileId, admin.Id, businessName);

            context.Users.Add(admin);
            context.SellerProfiles.Add(sellerProfile);
            await SeedInvoiceCoreAsync(context, sellerProfile.Id);
            return sellerProfile;
        }

        private static async Task SeedInvoiceCoreAsync(ApplicationDbContext context, int? sellerProfileId)
        {
            var client = new Client
            {
                Id = 1,
                Name = "FreshMooz Buyer",
                Email = "buyer@example.com",
                PhoneNumber = "9876543210",
                TaxIdentificationNumber = "29ABCDE1234F1Z5",
                TenantId = 1,
                CreatedAt = DateTime.UtcNow
            };
            var product = new Product
            {
                Id = 1,
                Name = "Cow Ghee",
                SKU = "GHEE-001",
                Quantity = 10,
                Price = 450,
                CostPrice = 300,
                GstRate = 5,
                HsnCode = "0405",
                TenantId = 1,
                CreatedAt = DateTime.UtcNow
            };
            var order = new Order
            {
                Id = 1,
                OrderNumber = "ORD-0001",
                ClientId = client.Id,
                ProductId = product.Id,
                Quantity = 2,
                UnitPrice = 450,
                TotalAmount = 900,
                PaymentMethod = PaymentMethod.UPI,
                InvoiceStatus = InvoiceStatus.Paid,
                OrderDate = DateTime.UtcNow.Date,
                ShippingName = "FreshMooz Buyer",
                ShippingPhone = "9876543210",
                ShippingAddressLine1 = "Test Street",
                ShippingCity = "Bengaluru",
                ShippingState = "Karnataka",
                ShippingPostalCode = "560001",
                ShippingCountry = "India",
                TenantId = 1,
                CreatedAt = DateTime.UtcNow,
                Items = new List<OrderItem>
                {
                    new()
                    {
                        Id = 1,
                        ProductId = product.Id,
                        ProductName = product.Name,
                        Unit = product.Unit,
                        Quantity = 2,
                        UnitPrice = 450,
                        TenantId = 1
                    }
                }
            };
            var invoice = new Invoice
            {
                Id = 1,
                InvoiceNumber = "INV0001",
                OrderId = order.Id,
                Amount = 900,
                PaymentMethod = PaymentMethod.UPI,
                ReferenceNumber = "PAY-001",
                Status = InvoiceStatus.Paid,
                InvoiceDate = DateTime.UtcNow.Date,
                CreatedAt = DateTime.UtcNow,
                CreatedUtc = DateTime.UtcNow,
                TenantId = 1,
                SellerProfileId = sellerProfileId
            };

            context.Clients.Add(client);
            context.Products.Add(product);
            context.Orders.Add(order);
            context.Invoices.Add(invoice);
            await context.SaveChangesAsync();
        }

        private static async Task SeedOrderCoreAsync(ApplicationDbContext context, string? companyName, string? gstin)
        {
            var client = new Client
            {
                Id = 1,
                Name = "FreshMooz Buyer",
                ReferenceName = "FreshMooz Buyer",
                CompanyName = companyName,
                Gstin = gstin,
                ClientType = "Wholesale",
                TenantId = 1,
                CreatedAt = DateTime.UtcNow,
                IsActive = true
            };
            var product = new Product
            {
                Id = 1,
                Name = "Cow Ghee",
                SKU = "GHEE-001",
                Quantity = 10,
                Price = 450,
                CostPrice = 300,
                TenantId = 1,
                CreatedAt = DateTime.UtcNow
            };
            var order = new Order
            {
                Id = 1,
                OrderNumber = "ORD-0001",
                ClientId = client.Id,
                ProductId = product.Id,
                Quantity = 1,
                UnitPrice = 100,
                TotalAmount = 100,
                PaymentMethod = PaymentMethod.UPI,
                InvoiceStatus = InvoiceStatus.Unpaid,
                OrderDate = DateTime.UtcNow.Date,
                ShippingName = "FreshMooz Buyer",
                TenantId = 1,
                CreatedAt = DateTime.UtcNow
            };

            context.Clients.Add(client);
            context.Products.Add(product);
            context.Orders.Add(order);
            await context.SaveChangesAsync();
        }

        private static ApplicationUser CreateAdminUser(string id, string email)
        {
            return new ApplicationUser
            {
                Id = id,
                UserName = email,
                NormalizedUserName = email.ToUpperInvariant(),
                Email = email,
                NormalizedEmail = email.ToUpperInvariant(),
                EmailConfirmed = true,
                Role = "Admin",
                TenantId = 1,
                IsActive = true,
                SecurityStamp = Guid.NewGuid().ToString("N")
            };
        }

        private static SellerProfile CreateSellerProfile(int id, string adminUserId, string businessName)
        {
            return new SellerProfile
            {
                Id = id,
                TenantId = 1,
                AdminUserId = adminUserId,
                BusinessName = businessName,
                Gstin = "06DBRPS5510N1ZZ",
                Address = "HOUSE NO 3, MOHYAL COLONY, DPS Gurgaon Infant Wing, Sector 40, Gurugram, Haryana, 122001",
                State = "Haryana",
                GstStateCode = "06",
                AccountName = "Standard Paneer Gurugram",
                BankName = "IndusInd",
                AccountNumber = "252010000009",
                IfscCode = "INDB0000518",
                AuthorizedSignatory = "Bhupinder Singh Bali",
                CreatedAt = DateTime.UtcNow
            };
        }

        private sealed class PdfFixture : IAsyncDisposable
        {
            private readonly SqliteConnection _connection;

            private PdfFixture(SqliteConnection connection, ApplicationDbContext context)
            {
                _connection = connection;
                Context = context;
            }

            public ApplicationDbContext Context { get; }

            public static async Task<PdfFixture> CreateAsync()
            {
                var connection = new SqliteConnection("DataSource=:memory:");
                await connection.OpenAsync();

                var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                    .UseSqlite(connection)
                    .Options;

                var context = new ApplicationDbContext(options);
                await context.Database.EnsureCreatedAsync();

                return new PdfFixture(connection, context);
            }

            public async ValueTask DisposeAsync()
            {
                await Context.DisposeAsync();
                await _connection.DisposeAsync();
            }
        }
    }
}
