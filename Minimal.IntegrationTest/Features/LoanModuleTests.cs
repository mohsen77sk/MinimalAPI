using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Minimal.Api.Features.Accounts.Commands;
using Minimal.Api.Features.Accounts.Models;
using Minimal.Api.Features.Loans.Commands;
using Minimal.Api.Features.Loans.Models;
using Minimal.Api.Models;
using Minimal.DataAccess;
using Minimal.Domain;
using Minimal.IntegrationTest.Helpers;

namespace Minimal.IntegrationTest.Features;

[Collection("Integration tests")]
public class LoanModuleTests : BaseModuleTests
{
    public LoanModuleTests(TestWebApplicationFactory<Program> factory) : base(factory)
    {
    }

    public static IEnumerable<object[]> InvalidLoansForCreate => new[]
    {
        new object[] { new CreateLoan { AccountId = 0, LoanTypeId = 1, CreateDate = DateTimeOffset.UtcNow, Amount = 1000, InstallmentCount = 1, InstallmentInterval = 1 }, "AccountId" },
        new object[] { new CreateLoan { AccountId = 1, LoanTypeId = 0, CreateDate = DateTimeOffset.UtcNow, Amount = 1000, InstallmentCount = 1, InstallmentInterval = 1 }, "LoanTypeId" },
        new object[] { new CreateLoan { AccountId = 1, LoanTypeId = 1, CreateDate = DateTimeOffset.UtcNow.AddDays(1), Amount = 1000, InstallmentCount = 1, InstallmentInterval = 1 }, "CreateDate" },
        new object[] { new CreateLoan { AccountId = 1, LoanTypeId = 1, CreateDate = DateTimeOffset.UtcNow, Amount = 0, InstallmentCount = 1, InstallmentInterval = 1 }, "Amount" },
        new object[] { new CreateLoan { AccountId = 1, LoanTypeId = 1, CreateDate = DateTimeOffset.UtcNow, Amount = 1000, InstallmentCount = 0, InstallmentInterval = 1 }, "InstallmentCount" },
        new object[] { new CreateLoan { AccountId = 1, LoanTypeId = 1, CreateDate = DateTimeOffset.UtcNow, Amount = 1000, InstallmentCount = 51, InstallmentInterval = 1 }, "InstallmentCount" },
        new object[] { new CreateLoan { AccountId = 1, LoanTypeId = 1, CreateDate = DateTimeOffset.UtcNow, Amount = 1000, InstallmentCount = 1, InstallmentInterval = 0 }, "InstallmentInterval" },
        new object[] { new CreateLoan { AccountId = 1, LoanTypeId = 1, CreateDate = DateTimeOffset.UtcNow, Amount = 1000, InstallmentCount = 1, InstallmentInterval = 13 }, "InstallmentInterval" },
        new object[] { new CreateLoan { AccountId = 1, LoanTypeId = 1, CreateDate = DateTimeOffset.UtcNow, Amount = 1000, InstallmentCount = 1, InstallmentInterval = 1, InterestRates = -1 }, "InterestRates" },
        new object[] { new CreateLoan { AccountId = 1, LoanTypeId = 1, CreateDate = DateTimeOffset.UtcNow, Amount = 1000, InstallmentCount = 1, InstallmentInterval = 1, InterestRates = 101 }, "InterestRates" },
    };

    public static IEnumerable<object[]> InvalidPayments => new[]
    {
        new object[] { new CreatePaymentLoan { LoanId = 0, PaymentDate = DateTimeOffset.UtcNow, Amount = 100 }, "LoanId" },
        new object[] { new CreatePaymentLoan { LoanId = 1, PaymentDate = DateTimeOffset.UtcNow.AddDays(1), Amount = 100 }, "PaymentDate" },
        new object[] { new CreatePaymentLoan { LoanId = 1, PaymentDate = DateTimeOffset.UtcNow, Amount = 0 }, "Amount" },
    };

    public static IEnumerable<object[]> InvalidReversePayments => new[]
    {
        new object[] { new CreateReversePaymentLoan { LoanId = 1 }, "Id" },
        new object[] { new CreateReversePaymentLoan { Id = 1 }, "LoanId" },
    };

    [Theory]
    [MemberData(nameof(InvalidLoansForCreate))]
    public async Task CreateLoanRejectsInvalidInput(CreateLoan request, string propertyName)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/loan", request);

        await AssertValidationErrorAsync(response, propertyName);
    }

    [Theory]
    [MemberData(nameof(InvalidPayments))]
    public async Task CreatePaymentRejectsInvalidInput(CreatePaymentLoan request, string propertyName)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/loan/payment", request);

        await AssertValidationErrorAsync(response, propertyName);
    }

    [Theory]
    [MemberData(nameof(InvalidReversePayments))]
    public async Task ReversePaymentRejectsInvalidInput(CreateReversePaymentLoan request, string propertyName)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/loan/reversePayment", request);

        await AssertValidationErrorAsync(response, propertyName);
    }

    [Fact]
    public async Task CreateLoanReturnsLoanAndGeneratedInstallments()
    {
        LoanTestContext? testContext = null;

        try
        {
            testContext = await CreateLoanTestContextAsync();
            var loan = await CreateLoanAsync(testContext);

            Assert.True(loan.Id > 0);
            Assert.False(string.IsNullOrWhiteSpace(loan.Code));
            Assert.Equal(testContext.AccountId, loan.Account.Id);
            Assert.Equal(testContext.LoanTypeId, loan.LoanTypeId);
            Assert.Equal(10000, loan.Amount);
            Assert.Equal(5000, loan.InstallmentAmount);
            Assert.Equal(2, loan.InstallmentCount);
            Assert.Equal(1, loan.InstallmentInterval);
            Assert.Equal(0, loan.InterestRates);
            Assert.Equal("Loan module integration test", loan.Note);
            Assert.True(loan.IsActive);

            var getResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var fetchedLoan = await getResponse.Content.ReadFromJsonAsync<LoanGetDto>();
            Assert.NotNull(fetchedLoan);
            Assert.Equal(loan.Id, fetchedLoan.Id);
            Assert.Equal(loan.Code, fetchedLoan.Code);
            Assert.Equal(loan.Amount, fetchedLoan.Amount);
            Assert.Equal(loan.Note, fetchedLoan.Note);

            var installmentsResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}/installments");
            Assert.Equal(HttpStatusCode.OK, installmentsResponse.StatusCode);
            var installments = await installmentsResponse.Content.ReadFromJsonAsync<List<LoanInstallmentsGetDto>>();
            Assert.NotNull(installments);
            Assert.Collection(
                installments,
                first =>
                {
                    Assert.Equal(1, first.Number);
                    Assert.Equal(5000, first.Amount);
                    Assert.Equal(0, first.PaidAmount);
                    Assert.Equal(InstallmentStatus.Pending, first.Status);
                    Assert.Null(first.PaidDate);
                },
                second =>
                {
                    Assert.Equal(2, second.Number);
                    Assert.Equal(5000, second.Amount);
                    Assert.Equal(0, second.PaidAmount);
                    Assert.Equal(InstallmentStatus.Pending, second.Status);
                    Assert.Null(second.PaidDate);
                });
        }
        finally
        {
            if (testContext is not null)
            {
                await CleanupLoanTestArtifactsAsync(testContext.Person.Id);
            }
        }
    }

    [Fact]
    public async Task UpdateLoanPersistsNote()
    {
        LoanTestContext? testContext = null;

        try
        {
            testContext = await CreateLoanTestContextAsync();
            var loan = await CreateLoanAsync(testContext);
            var update = new UpdateLoan
            {
                Id = loan.Id,
                AccountId = testContext.AccountId,
                Note = "Updated loan integration test"
            };

            var response = await _httpClient.PutAsJsonAsync("/api/loan", update);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<LoanGetDto>();
            Assert.NotNull(result);
            Assert.Equal(loan.Id, result.Id);
            Assert.Equal(update.Note, result.Note);
            Assert.True(result.IsActive);

            var getResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var savedLoan = await getResponse.Content.ReadFromJsonAsync<LoanGetDto>();
            Assert.NotNull(savedLoan);
            Assert.Equal(update.Note, savedLoan.Note);
        }
        finally
        {
            if (testContext is not null)
            {
                await CleanupLoanTestArtifactsAsync(testContext.Person.Id);
            }
        }
    }

    [Fact]
    public async Task ActiveLoanPreventsAccountClosureUntilTheLoanIsSettled()
    {
        LoanTestContext? testContext = null;

        try
        {
            testContext = await CreateLoanTestContextAsync();
            var loan = await CreateLoanAsync(testContext);
            var closeDate = DateTimeOffset.UtcNow;

            var blockedCloseResponse = await _httpClient.PostAsJsonAsync("/api/account/close", new CloseAccount
            {
                Id = testContext.AccountId,
                CloseDate = closeDate
            });

            Assert.Equal(HttpStatusCode.BadRequest, blockedCloseResponse.StatusCode);

            var accountResponse = await _httpClient.GetAsync($"/api/account/{testContext.AccountId}");
            Assert.Equal(HttpStatusCode.OK, accountResponse.StatusCode);
            var account = await accountResponse.Content.ReadFromJsonAsync<AccountGetDto>();
            Assert.NotNull(account);
            Assert.True(account.IsActive);
            Assert.Null(account.CloseDate);

            var accountBalanceResponse = await _httpClient.GetAsync($"/api/account/{testContext.AccountId}/balance");
            Assert.Equal(HttpStatusCode.OK, accountBalanceResponse.StatusCode);
            var accountBalance = await accountBalanceResponse.Content.ReadFromJsonAsync<AccountBalanceGetDto>();
            Assert.NotNull(accountBalance);
            Assert.Equal(1000, accountBalance.Balance);

            await CreatePaymentAsync(loan.Id, loan.Amount);

            var loanResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}");
            Assert.Equal(HttpStatusCode.OK, loanResponse.StatusCode);
            var settledLoan = await loanResponse.Content.ReadFromJsonAsync<LoanGetDto>();
            Assert.NotNull(settledLoan);
            Assert.False(settledLoan.IsActive);

            var closeAfterSettlementResponse = await _httpClient.PostAsJsonAsync("/api/account/close", new CloseAccount
            {
                Id = testContext.AccountId,
                CloseDate = DateTimeOffset.UtcNow
            });

            Assert.Equal(HttpStatusCode.OK, closeAfterSettlementResponse.StatusCode);
            var closedAccount = await closeAfterSettlementResponse.Content.ReadFromJsonAsync<AccountGetDto>();
            Assert.NotNull(closedAccount);
            Assert.False(closedAccount.IsActive);
            Assert.NotNull(closedAccount.CloseDate);

            var closedBalanceResponse = await _httpClient.GetAsync($"/api/account/{testContext.AccountId}/balance");
            Assert.Equal(HttpStatusCode.OK, closedBalanceResponse.StatusCode);
            var closedBalance = await closedBalanceResponse.Content.ReadFromJsonAsync<AccountBalanceGetDto>();
            Assert.NotNull(closedBalance);
            Assert.Equal(0, closedBalance.Balance);
        }
        finally
        {
            if (testContext is not null)
            {
                await CleanupLoanTestArtifactsAsync(testContext.Person.Id);
            }
        }
    }

    [Fact]
    public async Task CreatePaymentAllocatesAmountToInstallments()
    {
        LoanTestContext? testContext = null;

        try
        {
            testContext = await CreateLoanTestContextAsync();
            var loan = await CreateLoanAsync(testContext);
            var paymentDate = DateTimeOffset.UtcNow;
            var paymentRequest = new CreatePaymentLoan
            {
                LoanId = loan.Id,
                PaymentDate = paymentDate,
                Amount = 1000,
                Note = "Partial payment integration test"
            };

            var response = await _httpClient.PostAsJsonAsync("/api/loan/payment", paymentRequest);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var payment = await response.Content.ReadFromJsonAsync<LoanPaymentsGetDto>();
            Assert.NotNull(payment);
            Assert.True(payment.Id > 0);
            Assert.Equal(paymentRequest.Amount, payment.Amount);
            Assert.Equal(paymentRequest.PaymentDate, payment.PaymentDate);
            Assert.False(string.IsNullOrWhiteSpace(payment.DocumentCode));
            Assert.Equal(paymentRequest.Note, payment.Note);

            var paymentsResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}/payments");
            Assert.Equal(HttpStatusCode.OK, paymentsResponse.StatusCode);
            var payments = await paymentsResponse.Content.ReadFromJsonAsync<List<LoanPaymentsGetDto>>();
            Assert.NotNull(payments);
            Assert.Collection(payments, item => Assert.Equal(payment.Id, item.Id));

            var installmentsResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}/installments");
            Assert.Equal(HttpStatusCode.OK, installmentsResponse.StatusCode);
            var installments = await installmentsResponse.Content.ReadFromJsonAsync<List<LoanInstallmentsGetDto>>();
            Assert.NotNull(installments);
            Assert.Equal(1000, installments[0].PaidAmount);
            Assert.Equal(InstallmentStatus.PartiallyPaid, installments[0].Status);
            Assert.Null(installments[0].PaidDate);
            Assert.Equal(0, installments[1].PaidAmount);
            Assert.Equal(InstallmentStatus.Pending, installments[1].Status);
        }
        finally
        {
            if (testContext is not null)
            {
                await CleanupLoanTestArtifactsAsync(testContext.Person.Id);
            }
        }
    }

    [Fact]
    public async Task ReversingPaymentRestoresInstallmentAndHidesReversedPayment()
    {
        LoanTestContext? testContext = null;

        try
        {
            testContext = await CreateLoanTestContextAsync();
            var loan = await CreateLoanAsync(testContext);
            var payment = await CreatePaymentAsync(loan.Id, 1000);

            var reverseResponse = await _httpClient.PostAsJsonAsync("/api/loan/reversePayment", new CreateReversePaymentLoan
            {
                LoanId = loan.Id,
                Id = payment.Id,
                Note = "Reverse partial payment integration test"
            });

            Assert.Equal(HttpStatusCode.OK, reverseResponse.StatusCode);
            var reversedPayment = await reverseResponse.Content.ReadFromJsonAsync<LoanPaymentsGetDto>();
            Assert.NotNull(reversedPayment);
            Assert.Equal(payment.Id, reversedPayment.Id);

            var paymentsResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}/payments");
            Assert.Equal(HttpStatusCode.OK, paymentsResponse.StatusCode);
            var payments = await paymentsResponse.Content.ReadFromJsonAsync<List<LoanPaymentsGetDto>>();
            Assert.NotNull(payments);
            Assert.Empty(payments);

            var installmentsResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}/installments");
            Assert.Equal(HttpStatusCode.OK, installmentsResponse.StatusCode);
            var installments = await installmentsResponse.Content.ReadFromJsonAsync<List<LoanInstallmentsGetDto>>();
            Assert.NotNull(installments);
            Assert.Equal(0, installments[0].PaidAmount);
            Assert.Equal(InstallmentStatus.Pending, installments[0].Status);
            Assert.Null(installments[0].PaidDate);

            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var paymentEntity = await context.LoanPayments
                .Include(x => x.Document)
                .SingleAsync(x => x.Id == payment.Id);
            Assert.Equal(DocumentStatusEnum.Reversed, paymentEntity.Document.Status);
            Assert.True(await context.Documents.AnyAsync(x =>
                x.RefDocumentId == paymentEntity.DocumentId &&
                x.DocumentType.Code == "15"));
        }
        finally
        {
            if (testContext is not null)
            {
                await CleanupLoanTestArtifactsAsync(testContext.Person.Id);
            }
        }
    }

    [Fact]
    public async Task ReversingPaymentForAnotherLoanReturnsNotFoundWithoutChangingEitherLoan()
    {
        LoanTestContext? testContext = null;

        try
        {
            testContext = await CreateLoanTestContextAsync();
            var firstLoan = await CreateLoanAsync(testContext);
            var secondLoan = await CreateLoanAsync(testContext);
            var payment = await CreatePaymentAsync(firstLoan.Id, 1000);

            var reverseResponse = await _httpClient.PostAsJsonAsync("/api/loan/reversePayment", new CreateReversePaymentLoan
            {
                LoanId = secondLoan.Id,
                Id = payment.Id
            });

            Assert.Equal(HttpStatusCode.NotFound, reverseResponse.StatusCode);

            var firstPaymentsResponse = await _httpClient.GetAsync($"/api/loan/{firstLoan.Id}/payments");
            Assert.Equal(HttpStatusCode.OK, firstPaymentsResponse.StatusCode);
            var firstPayments = await firstPaymentsResponse.Content.ReadFromJsonAsync<List<LoanPaymentsGetDto>>();
            Assert.NotNull(firstPayments);
            Assert.Collection(firstPayments, item => Assert.Equal(payment.Id, item.Id));

            var firstInstallmentsResponse = await _httpClient.GetAsync($"/api/loan/{firstLoan.Id}/installments");
            Assert.Equal(HttpStatusCode.OK, firstInstallmentsResponse.StatusCode);
            var firstInstallments = await firstInstallmentsResponse.Content.ReadFromJsonAsync<List<LoanInstallmentsGetDto>>();
            Assert.NotNull(firstInstallments);
            Assert.Equal(1000, firstInstallments[0].PaidAmount);
            Assert.Equal(InstallmentStatus.PartiallyPaid, firstInstallments[0].Status);

            var secondPaymentsResponse = await _httpClient.GetAsync($"/api/loan/{secondLoan.Id}/payments");
            Assert.Equal(HttpStatusCode.OK, secondPaymentsResponse.StatusCode);
            var secondPayments = await secondPaymentsResponse.Content.ReadFromJsonAsync<List<LoanPaymentsGetDto>>();
            Assert.NotNull(secondPayments);
            Assert.Empty(secondPayments);

            var secondInstallmentsResponse = await _httpClient.GetAsync($"/api/loan/{secondLoan.Id}/installments");
            Assert.Equal(HttpStatusCode.OK, secondInstallmentsResponse.StatusCode);
            var secondInstallments = await secondInstallmentsResponse.Content.ReadFromJsonAsync<List<LoanInstallmentsGetDto>>();
            Assert.NotNull(secondInstallments);
            Assert.All(secondInstallments, installment =>
            {
                Assert.Equal(0, installment.PaidAmount);
                Assert.Equal(InstallmentStatus.Pending, installment.Status);
            });
        }
        finally
        {
            if (testContext is not null)
            {
                await CleanupLoanTestArtifactsAsync(testContext.Person.Id);
            }
        }
    }

    [Fact]
    public async Task PaymentAboveRemainingBalanceIsRejectedWithoutChangingInstallments()
    {
        LoanTestContext? testContext = null;

        try
        {
            testContext = await CreateLoanTestContextAsync();
            var loan = await CreateLoanAsync(testContext);
            var response = await _httpClient.PostAsJsonAsync("/api/loan/payment", new CreatePaymentLoan
            {
                LoanId = loan.Id,
                PaymentDate = DateTimeOffset.UtcNow,
                Amount = loan.Amount + 1
            });

            await AssertValidationErrorAsync(response, "Amount");

            var paymentsResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}/payments");
            Assert.Equal(HttpStatusCode.OK, paymentsResponse.StatusCode);
            var payments = await paymentsResponse.Content.ReadFromJsonAsync<List<LoanPaymentsGetDto>>();
            Assert.NotNull(payments);
            Assert.Empty(payments);

            var installmentsResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}/installments");
            Assert.Equal(HttpStatusCode.OK, installmentsResponse.StatusCode);
            var installments = await installmentsResponse.Content.ReadFromJsonAsync<List<LoanInstallmentsGetDto>>();
            Assert.NotNull(installments);
            Assert.All(installments, installment => Assert.Equal(0, installment.PaidAmount));
        }
        finally
        {
            if (testContext is not null)
            {
                await CleanupLoanTestArtifactsAsync(testContext.Person.Id);
            }
        }
    }

    [Fact]
    public async Task FullPaymentClosesLoanAndMarksAllInstallmentsPaid()
    {
        LoanTestContext? testContext = null;

        try
        {
            testContext = await CreateLoanTestContextAsync();
            var loan = await CreateLoanAsync(testContext);
            var payment = await CreatePaymentAsync(loan.Id, loan.Amount);

            Assert.Equal(loan.Amount, payment.Amount);

            var getResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var closedLoan = await getResponse.Content.ReadFromJsonAsync<LoanGetDto>();
            Assert.NotNull(closedLoan);
            Assert.False(closedLoan.IsActive);
            Assert.Equal(payment.PaymentDate, closedLoan.CloseDate);

            var installmentsResponse = await _httpClient.GetAsync($"/api/loan/{loan.Id}/installments");
            Assert.Equal(HttpStatusCode.OK, installmentsResponse.StatusCode);
            var installments = await installmentsResponse.Content.ReadFromJsonAsync<List<LoanInstallmentsGetDto>>();
            Assert.NotNull(installments);
            Assert.All(installments, installment =>
            {
                Assert.Equal(InstallmentStatus.Paid, installment.Status);
                Assert.Equal(installment.Amount, installment.PaidAmount);
                Assert.Equal(payment.PaymentDate, installment.PaidDate);
            });

            var reverseResponse = await _httpClient.PostAsJsonAsync("/api/loan/reversePayment", new CreateReversePaymentLoan
            {
                LoanId = loan.Id,
                Id = payment.Id
            });
            Assert.Equal(HttpStatusCode.BadRequest, reverseResponse.StatusCode);
        }
        finally
        {
            if (testContext is not null)
            {
                await CleanupLoanTestArtifactsAsync(testContext.Person.Id);
            }
        }
    }

    [Fact]
    public async Task GetAllLoansFiltersByCodeAndStatus()
    {
        LoanTestContext? testContext = null;

        try
        {
            testContext = await CreateLoanTestContextAsync();
            var loan = await CreateLoanAsync(testContext);

            var response = await _httpClient.GetAsync(
                $"/api/loan/all?Search={Uri.EscapeDataString(loan.Code)}&IsActive=true&Page=1&PageSize=1");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<PageList<LoanGetDto>>();
            Assert.NotNull(result);
            Assert.Equal(1, result.Total);
            Assert.Equal(1, result.Page);
            Assert.Equal(1, result.PageSize);
            Assert.Collection(result.Items, item => Assert.Equal(loan.Id, item.Id));
        }
        finally
        {
            if (testContext is not null)
            {
                await CleanupLoanTestArtifactsAsync(testContext.Person.Id);
            }
        }
    }

    [Fact]
    public async Task LoanEndpointsReturnExpectedNotFoundResponses()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _httpClient.GetAsync("/api/loan/2147483647")).StatusCode);

        var updateResponse = await _httpClient.PutAsJsonAsync("/api/loan", new UpdateLoan
        {
            Id = int.MaxValue,
            AccountId = 1
        });
        Assert.Equal(HttpStatusCode.NotFound, updateResponse.StatusCode);

        var paymentResponse = await _httpClient.PostAsJsonAsync("/api/loan/payment", new CreatePaymentLoan
        {
            LoanId = int.MaxValue,
            PaymentDate = DateTimeOffset.UtcNow,
            Amount = 1
        });
        Assert.Equal(HttpStatusCode.NotFound, paymentResponse.StatusCode);

        var reverseResponse = await _httpClient.PostAsJsonAsync("/api/loan/reversePayment", new CreateReversePaymentLoan
        {
            LoanId = int.MaxValue,
            Id = 1
        });
        Assert.Equal(HttpStatusCode.NotFound, reverseResponse.StatusCode);

        var installmentsResponse = await _httpClient.GetAsync("/api/loan/2147483647/installments");
        Assert.Equal(HttpStatusCode.OK, installmentsResponse.StatusCode);
        var installments = await installmentsResponse.Content.ReadFromJsonAsync<List<LoanInstallmentsGetDto>>();
        Assert.NotNull(installments);
        Assert.Empty(installments);

        var paymentsResponse = await _httpClient.GetAsync("/api/loan/2147483647/payments");
        Assert.Equal(HttpStatusCode.OK, paymentsResponse.StatusCode);
        var payments = await paymentsResponse.Content.ReadFromJsonAsync<List<LoanPaymentsGetDto>>();
        Assert.NotNull(payments);
        Assert.Empty(payments);
    }

    private async Task<LoanTestContext> CreateLoanTestContextAsync()
    {
        var person = await CreateNewPerson();
        var setupComplete = false;

        try
        {
            var accountType = await GetRowFromDbAsync<AccountType>(x => x.Code == "2101");
            var accountResponse = await _httpClient.PostAsJsonAsync("/api/account", new CreateAccount
            {
                AccountTypeId = accountType.Id,
                InitCredit = 1000,
                CreateDate = DateTimeOffset.UtcNow.AddDays(-3),
                PersonId = [person.Id],
                Note = "Loan module account test"
            });

            Assert.Equal(HttpStatusCode.OK, accountResponse.StatusCode);
            var account = await accountResponse.Content.ReadFromJsonAsync<AccountGetDto>();
            Assert.NotNull(account);

            var loanType = await GetRowFromDbAsync<LoanType>(x => x.Code == "1201");
            setupComplete = true;
            return new LoanTestContext(person, account.Id, loanType.Id);
        }
        finally
        {
            if (!setupComplete)
            {
                await CleanupLoanTestArtifactsAsync(person.Id);
            }
        }
    }

    private async Task<LoanGetDto> CreateLoanAsync(LoanTestContext testContext)
    {
        var request = new CreateLoan
        {
            AccountId = testContext.AccountId,
            LoanTypeId = testContext.LoanTypeId,
            CreateDate = DateTimeOffset.UtcNow.AddDays(-1),
            Amount = 10000,
            InstallmentCount = 2,
            InstallmentInterval = 1,
            InterestRates = 0,
            Note = "Loan module integration test"
        };
        var response = await _httpClient.PostAsJsonAsync("/api/loan", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var loan = await response.Content.ReadFromJsonAsync<LoanGetDto>();
        Assert.NotNull(loan);
        return loan;
    }

    private async Task<LoanPaymentsGetDto> CreatePaymentAsync(int loanId, decimal amount)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/loan/payment", new CreatePaymentLoan
        {
            LoanId = loanId,
            PaymentDate = DateTimeOffset.UtcNow,
            Amount = amount,
            Note = "Loan payment integration test"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payment = await response.Content.ReadFromJsonAsync<LoanPaymentsGetDto>();
        Assert.NotNull(payment);
        return payment;
    }

    private async Task AssertValidationErrorAsync(HttpResponseMessage response, string propertyName)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<ValidationError>();
        Assert.NotNull(result);
        Assert.NotNull(result.Errors);
        Assert.True(result.Errors.ContainsKey(propertyName), $"Expected an error for {propertyName}.");
    }

    private async Task CleanupLoanTestArtifactsAsync(int personId)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var accountIds = await context.Accounts
            .Where(x => x.People.Any(person => person.Id == personId))
            .Select(x => x.Id)
            .ToListAsync();
        var loanIds = await context.Loans
            .Where(x => accountIds.Contains(x.AccountId))
            .Select(x => x.Id)
            .ToListAsync();

        var installmentIds = await context.LoanInstallments
            .Where(x => loanIds.Contains(x.LoanId))
            .Select(x => x.Id)
            .ToListAsync();
        var paymentIds = await context.LoanPayments
            .Where(x => loanIds.Contains(x.LoanId))
            .Select(x => x.Id)
            .ToListAsync();
        var allocations = await context.LoanPaymentAllocations
            .Where(x => paymentIds.Contains(x.PaymentId) || installmentIds.Contains(x.InstallmentId))
            .ToListAsync();
        context.LoanPaymentAllocations.RemoveRange(allocations);
        await context.SaveChangesAsync();

        var payments = await context.LoanPayments
            .Where(x => loanIds.Contains(x.LoanId))
            .ToListAsync();
        context.LoanPayments.RemoveRange(payments);
        await context.SaveChangesAsync();

        var detailIds = await context.AccountDetails
            .Where(x =>
                (x.AccountId.HasValue && accountIds.Contains(x.AccountId.Value)) ||
                (x.LoanId.HasValue && loanIds.Contains(x.LoanId.Value)))
            .Select(x => x.Id)
            .ToListAsync();
        var documents = await context.Documents
            .Include(x => x.DocumentItems)
            .Where(x => x.DocumentItems.Any(item =>
                item.AccountDetailId.HasValue && detailIds.Contains(item.AccountDetailId.Value)))
            .ToListAsync();
        context.Documents.RemoveRange(documents);
        await context.SaveChangesAsync();

        var installments = await context.LoanInstallments
            .Where(x => loanIds.Contains(x.LoanId))
            .ToListAsync();
        context.LoanInstallments.RemoveRange(installments);
        await context.SaveChangesAsync();

        var accountDetails = await context.AccountDetails
            .Where(x => detailIds.Contains(x.Id))
            .ToListAsync();
        context.AccountDetails.RemoveRange(accountDetails);
        await context.SaveChangesAsync();

        var loans = await context.Loans
            .Where(x => loanIds.Contains(x.Id))
            .ToListAsync();
        context.Loans.RemoveRange(loans);
        await context.SaveChangesAsync();

        var accounts = await context.Accounts
            .Where(x => accountIds.Contains(x.Id))
            .ToListAsync();
        context.Accounts.RemoveRange(accounts);
        await context.SaveChangesAsync();

        var person = await context.People
            .SingleOrDefaultAsync(x => x.Id == personId &&
                !context.Accounts.Any(account => account.People.Any(accountPerson => accountPerson.Id == x.Id)));
        if (person is not null)
        {
            context.People.Remove(person);
            await context.SaveChangesAsync();
        }
    }

    private sealed record LoanTestContext(Person Person, int AccountId, int LoanTypeId);
}
