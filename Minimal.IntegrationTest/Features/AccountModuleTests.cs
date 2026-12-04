using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Minimal.Api.Features.AccountTransactions.Commands;
using Minimal.Api.Features.AccountTransactions.Models;
using Minimal.Api.Features.Accounts.Commands;
using Minimal.Api.Features.Accounts.Models;
using Minimal.Api.Features.People.Models;
using Minimal.Api.Models;
using Minimal.DataAccess;
using Minimal.Domain;
using Minimal.IntegrationTest.Helpers;

namespace Minimal.IntegrationTest.Features;

[Collection("Integration tests")]
public class AccountModuleTests : BaseModuleTests
{
    public AccountModuleTests(TestWebApplicationFactory<Program> factory) : base(factory)
    {
    }

    public static IEnumerable<object[]> InvalidAccountsForCreate => new[]
    {
        new object[] { new CreateAccount { PersonId = [], AccountTypeId = 0 }, "AccountTypeId", "'Account Type Id' must not be empty." },
        new object[] { new CreateAccount { PersonId = [], AccountTypeId = 1 }, "PersonId", "'Person Id' must not be empty." },
        new object[] { new CreateAccount { PersonId = [1], AccountTypeId = 1, InitCredit = 0 }, "InitCredit", "'Init Credit' must be greater than or equal to '1000'." },
        new object[] { new CreateAccount { PersonId = [1], AccountTypeId = 1, InitCredit = 1000, CreateDate = DateTimeOffset.UtcNow.AddDays(1) }, "CreateDate", null! },
    };

    public static IEnumerable<object[]> InvalidAccountsForUpdate => new[]
    {
        new object[] { new UpdateAccount { Id = 0, PersonId = [1] }, "Id" },
        new object[] { new UpdateAccount { Id = 1, PersonId = [] }, "PersonId" },
    };

    public static IEnumerable<object[]> InvalidAccountsForClose => new[]
    {
        new object[] { new CloseAccount { Id = 0 }, "Id" },
        new object[] { new CloseAccount { Id = 1, CloseDate = DateTimeOffset.UtcNow.AddDays(1) }, "CloseDate" },
    };

    [Theory]
    [MemberData(nameof(InvalidAccountsForCreate))]
    public async Task CreateAccountWithValidationProblems(CreateAccount account, string propertyName, string? errorMessage)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/account", account);

        await AssertValidationErrorAsync(response, propertyName, errorMessage);
    }

    [Theory]
    [MemberData(nameof(InvalidAccountsForUpdate))]
    public async Task UpdateAccountWithValidationProblems(UpdateAccount account, string propertyName)
    {
        var response = await _httpClient.PutAsJsonAsync("/api/account", account);

        await AssertValidationErrorAsync(response, propertyName, null);
    }

    [Theory]
    [MemberData(nameof(InvalidAccountsForClose))]
    public async Task CloseAccountWithValidationProblems(CloseAccount account, string propertyName)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/account/close", account);

        await AssertValidationErrorAsync(response, propertyName, null);
    }

    [Fact]
    public async Task CreateAccountPersistsAccountAndOpeningBalance()
    {
        var person = await CreateNewPerson();
        int? accountId = null;

        try
        {
            var account = await CreateAccountForTestAsync(person);
            accountId = account.Id;

            Assert.True(account.Id > 0);
            Assert.False(string.IsNullOrWhiteSpace(account.Code));
            Assert.Contains(account.Persons, item => item.Id == person.Id);
            Assert.False(string.IsNullOrWhiteSpace(account.AccountTypeName));
            Assert.Equal("Account module integration test", account.Note);
            Assert.True(account.IsActive);

            var getResponse = await _httpClient.GetAsync($"/api/account/{account.Id}");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var fetchedAccount = await getResponse.Content.ReadFromJsonAsync<AccountGetDto>();
            Assert.NotNull(fetchedAccount);
            Assert.Equal(account.Id, fetchedAccount.Id);
            Assert.Equal(account.Code, fetchedAccount.Code);
            Assert.Equal(account.AccountTypeId, fetchedAccount.AccountTypeId);
            Assert.Equal(account.CreateDate, fetchedAccount.CreateDate);

            var balanceResponse = await _httpClient.GetAsync($"/api/account/{account.Id}/balance");
            Assert.Equal(HttpStatusCode.OK, balanceResponse.StatusCode);
            var balance = await balanceResponse.Content.ReadFromJsonAsync<AccountBalanceGetDto>();
            Assert.NotNull(balance);
            Assert.Equal(account.Id, balance.Id);
            Assert.Equal(1000, balance.Balance);
        }
        finally
        {
            await CleanupAccountTestArtifactsAsync(accountId, [person.Id]);
        }
    }

    [Fact]
    public async Task CreateAccountRejectsMissingPerson()
    {
        var accountType = await GetRowFromDbAsync<AccountType>(x => x.Code == "2101");
        var request = new CreateAccount
        {
            PersonId = [int.MaxValue],
            AccountTypeId = accountType.Id,
            CreateDate = DateTimeOffset.UtcNow.AddDays(-1),
            InitCredit = 1000
        };

        var response = await _httpClient.PostAsJsonAsync("/api/account", request);

        await AssertValidationErrorAsync(response, "PersonId", null);
    }

    [Fact]
    public async Task UpdateAccountReplacesPeopleAndUpdatesNote()
    {
        var originalPerson = await CreateNewPerson();
        var replacementPerson = await CreateNewPerson();
        int? accountId = null;

        try
        {
            var account = await CreateAccountForTestAsync(originalPerson);
            accountId = account.Id;
            var update = new UpdateAccount
            {
                Id = account.Id,
                PersonId = [replacementPerson.Id],
                Note = "Updated account integration test"
            };

            var response = await _httpClient.PutAsJsonAsync("/api/account", update);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<AccountGetDto>();
            Assert.NotNull(result);
            Assert.Equal(account.Id, result.Id);
            Assert.Equal(update.Note, result.Note);
            Assert.True(result.IsActive);
            Assert.Collection(result.Persons, person => Assert.Equal(replacementPerson.Id, person.Id));

            var getResponse = await _httpClient.GetAsync($"/api/account/{account.Id}");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var updatedAccount = await getResponse.Content.ReadFromJsonAsync<AccountGetDto>();
            Assert.NotNull(updatedAccount);
            Assert.Equal(update.Note, updatedAccount.Note);
            Assert.Collection(updatedAccount.Persons, person => Assert.Equal(replacementPerson.Id, person.Id));
        }
        finally
        {
            await CleanupAccountTestArtifactsAsync(accountId, [originalPerson.Id, replacementPerson.Id]);
        }
    }

    [Fact]
    public async Task CloseAccountSettlesBalanceAndRemovesAccountFromActiveLookup()
    {
        var person = await CreateNewPerson();
        int? accountId = null;

        try
        {
            var account = await CreateAccountForTestAsync(person);
            accountId = account.Id;
            var closeDate = DateTimeOffset.UtcNow.AddHours(-1);
            var response = await _httpClient.PostAsJsonAsync("/api/account/close", new CloseAccount
            {
                Id = account.Id,
                CloseDate = closeDate
            });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<AccountGetDto>();
            Assert.NotNull(result);
            Assert.Equal(account.Id, result.Id);
            Assert.Equal(closeDate, result.CloseDate);
            Assert.False(result.IsActive);

            var balanceResponse = await _httpClient.GetAsync($"/api/account/{account.Id}/balance");
            Assert.Equal(HttpStatusCode.OK, balanceResponse.StatusCode);
            var balance = await balanceResponse.Content.ReadFromJsonAsync<AccountBalanceGetDto>();
            Assert.NotNull(balance);
            Assert.Equal(0, balance.Balance);

            var lookupResponse = await _httpClient.GetAsync("/api/account/lookup");
            Assert.Equal(HttpStatusCode.OK, lookupResponse.StatusCode);
            var lookup = await lookupResponse.Content.ReadFromJsonAsync<List<LookupDto>>();
            Assert.NotNull(lookup);
            Assert.DoesNotContain(lookup, item => item.Id == account.Id);

            var updateClosedResponse = await _httpClient.PutAsJsonAsync("/api/account", new UpdateAccount
            {
                Id = account.Id,
                PersonId = [person.Id],
                Note = "Should not update"
            });
            Assert.Equal(HttpStatusCode.BadRequest, updateClosedResponse.StatusCode);
        }
        finally
        {
            await CleanupAccountTestArtifactsAsync(accountId, [person.Id]);
        }
    }

    [Fact]
    public async Task GetAllAccountsFiltersBySearchAndStatus()
    {
        var person = await CreateNewPerson();
        int? accountId = null;

        try
        {
            var account = await CreateAccountForTestAsync(person);
            accountId = account.Id;

            var response = await _httpClient.GetAsync(
                $"/api/account/all?Search={Uri.EscapeDataString(account.Code)}&IsActive=true&Page=1&PageSize=1");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<PageList<AccountGetDto>>();
            Assert.NotNull(result);
            Assert.Equal(1, result.Total);
            Assert.Equal(1, result.Page);
            Assert.Equal(1, result.PageSize);
            Assert.Collection(result.Items, item => Assert.Equal(account.Id, item.Id));
        }
        finally
        {
            await CleanupAccountTestArtifactsAsync(accountId, [person.Id]);
        }
    }

    [Fact]
    public async Task CreateAccountTransactionReturnsTheSourceAccountDetail()
    {
        var person = await CreateNewPerson();
        int? accountId = null;
        int? sourceAccountDetailId = null;
        int? offsetDetailId = null;

        try
        {
            var account = await CreateAccountForTestAsync(person);
            accountId = account.Id;

            using (var scope = _factory.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var accountEntity = await context.Accounts
                    .Include(x => x.AccountDetail)
                    .SingleAsync(x => x.Id == account.Id);
                Assert.NotEqual(accountEntity.Id, accountEntity.AccountDetail.Id);
                sourceAccountDetailId = accountEntity.AccountDetail.Id;

                var category = await context.AccountCategories.SingleAsync(x => x.Code == "2");
                var offsetDetail = new AccountDetail
                {
                    Code = $"TEST-{Guid.NewGuid():N}",
                    Title = "Transaction test offset",
                    AccountCategoryId = category.Id,
                    IsActive = true
                };
                context.AccountDetails.Add(offsetDetail);
                await context.SaveChangesAsync();
                offsetDetailId = offsetDetail.Id;
            }

            var request = new CreateAccountTransaction
            {
                SourceAccountId = account.Id,
                TransactionType = TransactionTypeEnum.Deposit,
                Date = DateTimeOffset.UtcNow,
                Amount = 1000,
                Note = $"Account detail transaction test {Guid.NewGuid():N}"
            };
            var response = await _httpClient.PostAsJsonAsync("/api/accountTransaction", request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<AccountTransactionGetDto>();
            Assert.NotNull(result);
            Assert.Equal(1000, result.Credit);
            Assert.Equal(0, result.Debit);

            using var verificationScope = _factory.Services.CreateScope();
            var verificationContext = verificationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var documentItem = await verificationContext.DocumentArticles
                .SingleAsync(x => x.Document.Code == result.Code && x.AccountDetailId == sourceAccountDetailId);

            Assert.Equal(documentItem.Id, result.Id);
        }
        finally
        {
            await CleanupAccountTestArtifactsAsync(accountId, [person.Id], offsetDetailId ?? 0);
        }
    }

    [Fact]
    public async Task WithdrawalUsesBalanceAtItsTransactionDate()
    {
        var person = await CreateNewPerson();
        int? accountId = null;

        try
        {
            var account = await CreateAccountForTestAsync(person);
            accountId = account.Id;
            var firstWithdrawalDate = DateTimeOffset.UtcNow.AddDays(-1);
            var laterDepositDate = DateTimeOffset.UtcNow.AddHours(-12);

            var firstWithdrawal = await _httpClient.PostAsJsonAsync("/api/accountTransaction", new CreateAccountTransaction
            {
                SourceAccountId = account.Id,
                TransactionType = TransactionTypeEnum.Withdrawal,
                Date = firstWithdrawalDate,
                Amount = 800
            });
            Assert.Equal(HttpStatusCode.OK, firstWithdrawal.StatusCode);

            var laterDeposit = await _httpClient.PostAsJsonAsync("/api/accountTransaction", new CreateAccountTransaction
            {
                SourceAccountId = account.Id,
                TransactionType = TransactionTypeEnum.Deposit,
                Date = laterDepositDate,
                Amount = 1000
            });
            Assert.Equal(HttpStatusCode.OK, laterDeposit.StatusCode);

            var backdatedWithdrawal = await _httpClient.PostAsJsonAsync("/api/accountTransaction", new CreateAccountTransaction
            {
                SourceAccountId = account.Id,
                TransactionType = TransactionTypeEnum.Withdrawal,
                Date = firstWithdrawalDate.AddHours(6),
                Amount = 500
            });

            await AssertValidationErrorAsync(backdatedWithdrawal, "Amount", null);

            var balanceResponse = await _httpClient.GetAsync($"/api/account/{account.Id}/balance");
            Assert.Equal(HttpStatusCode.OK, balanceResponse.StatusCode);
            var balance = await balanceResponse.Content.ReadFromJsonAsync<AccountBalanceGetDto>();
            Assert.NotNull(balance);
            Assert.Equal(1200, balance.Balance);
        }
        finally
        {
            await CleanupAccountTestArtifactsAsync(accountId, [person.Id]);
        }
    }

    [Fact]
    public async Task BackdatedWithdrawalCannotMakeALaterBalanceNegative()
    {
        var person = await CreateNewPerson();
        int? accountId = null;

        try
        {
            var account = await CreateAccountForTestAsync(person);
            accountId = account.Id;
            var laterWithdrawalDate = DateTimeOffset.UtcNow.AddHours(-12);

            var laterWithdrawal = await _httpClient.PostAsJsonAsync("/api/accountTransaction", new CreateAccountTransaction
            {
                SourceAccountId = account.Id,
                TransactionType = TransactionTypeEnum.Withdrawal,
                Date = laterWithdrawalDate,
                Amount = 800
            });
            Assert.Equal(HttpStatusCode.OK, laterWithdrawal.StatusCode);

            var backdatedWithdrawal = await _httpClient.PostAsJsonAsync("/api/accountTransaction", new CreateAccountTransaction
            {
                SourceAccountId = account.Id,
                TransactionType = TransactionTypeEnum.Withdrawal,
                Date = laterWithdrawalDate.AddHours(-6),
                Amount = 300
            });

            await AssertValidationErrorAsync(backdatedWithdrawal, "Amount", null);

            var balanceResponse = await _httpClient.GetAsync($"/api/account/{account.Id}/balance");
            Assert.Equal(HttpStatusCode.OK, balanceResponse.StatusCode);
            var balance = await balanceResponse.Content.ReadFromJsonAsync<AccountBalanceGetDto>();
            Assert.NotNull(balance);
            Assert.Equal(200, balance.Balance);
        }
        finally
        {
            await CleanupAccountTestArtifactsAsync(accountId, [person.Id]);
        }
    }

    [Fact]
    public async Task AccountQueriesReturnNotFoundForUnknownIds()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _httpClient.GetAsync("/api/account/2147483647")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _httpClient.GetAsync("/api/account/2147483647/balance")).StatusCode);

        var updateResponse = await _httpClient.PutAsJsonAsync("/api/account", new UpdateAccount
        {
            Id = int.MaxValue,
            PersonId = [1]
        });
        Assert.Equal(HttpStatusCode.NotFound, updateResponse.StatusCode);

        var closeResponse = await _httpClient.PostAsJsonAsync("/api/account/close", new CloseAccount
        {
            Id = int.MaxValue,
            CloseDate = DateTimeOffset.UtcNow
        });
        Assert.Equal(HttpStatusCode.NotFound, closeResponse.StatusCode);
    }

    private async Task<AccountGetDto> CreateAccountForTestAsync(Person person)
    {
        var accountType = await GetRowFromDbAsync<AccountType>(x => x.Code == "2101");
        var response = await _httpClient.PostAsJsonAsync("/api/account", new CreateAccount
        {
            PersonId = [person.Id],
            AccountTypeId = accountType.Id,
            CreateDate = DateTimeOffset.UtcNow.AddDays(-2),
            InitCredit = 1000,
            Note = "Account module integration test"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<AccountGetDto>();
        Assert.NotNull(result);
        return result;
    }

    private async Task AssertValidationErrorAsync(HttpResponseMessage response, string propertyName, string? errorMessage)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<ValidationError>();
        Assert.NotNull(result);
        Assert.NotNull(result.Errors);
        Assert.True(result.Errors.TryGetValue(propertyName, out var errors), $"Expected an error for {propertyName}.");
        Assert.NotNull(errors);
        if (errorMessage is not null)
        {
            Assert.Contains(errorMessage, errors);
        }
    }

    private async Task CleanupAccountTestArtifactsAsync(int? accountId, int[] personIds, params int[] additionalAccountDetailIds)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var account = accountId.HasValue
            ? await context.Accounts
                .Include(x => x.AccountDetail)
                .Include(x => x.People)
                .SingleOrDefaultAsync(x => x.Id == accountId.Value)
            : null;

        var accountDetailIds = additionalAccountDetailIds.Where(id => id > 0).ToList();
        if (account?.AccountDetail is not null)
        {
            accountDetailIds.Add(account.AccountDetail.Id);
        }

        if (accountDetailIds.Count > 0)
        {
            var documents = await context.Documents
                .Include(x => x.DocumentItems)
                .Where(x => x.DocumentItems.Any(item =>
                    item.AccountDetailId.HasValue && accountDetailIds.Contains(item.AccountDetailId.Value)))
                .ToListAsync();
            context.Documents.RemoveRange(documents);
            await context.SaveChangesAsync();

            var details = await context.AccountDetails
                .Where(x => accountDetailIds.Contains(x.Id))
                .ToListAsync();
            context.AccountDetails.RemoveRange(details);
            await context.SaveChangesAsync();
        }

        if (account is not null)
        {
            context.Accounts.Remove(account);
            await context.SaveChangesAsync();
        }

        if (personIds.Length > 0)
        {
            var orphanedPeople = await context.People
                .Where(person => personIds.Contains(person.Id) &&
                    !context.Accounts.Any(otherAccount => otherAccount.People.Any(accountPerson => accountPerson.Id == person.Id)))
                .ToListAsync();
            context.People.RemoveRange(orphanedPeople);
            await context.SaveChangesAsync();
        }
    }
}
