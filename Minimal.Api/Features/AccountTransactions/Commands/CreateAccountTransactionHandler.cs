using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Minimal.Api.Common.Accounting;
using Minimal.Api.Common.Accounting.Validators;
using Minimal.Api.Exceptions;
using Minimal.Api.Features.AccountTransactions.Models;
using Minimal.DataAccess;
using Minimal.Domain;

namespace Minimal.Api.Features.AccountTransactions.Commands;

public class CreateAccountTransactionHandler : IRequestHandler<CreateAccountTransaction, AccountTransactionGetDto>
{
    private readonly ApplicationDbContext _context;
    private readonly IStringLocalizer _localizer;
    private readonly DocumentValidator _documentValidator;

    public CreateAccountTransactionHandler(
        ApplicationDbContext context,
        IStringLocalizer<SharedResource> localizer,
        DocumentValidator documentValidator)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
        _documentValidator = documentValidator ?? throw new ArgumentNullException(nameof(documentValidator));
    }

    public async Task<AccountTransactionGetDto> Handle(CreateAccountTransaction request, CancellationToken cancellationToken)
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var sourceAccount = await _context.Accounts
            .Include(a => a.AccountType)
            .Include(a => a.AccountDetail)
            .FirstOrDefaultAsync(a => a.Id == request.SourceAccountId, cancellationToken);

        if (sourceAccount is null)
        {
            throw new ValidationException(nameof(request.SourceAccountId), _localizer.GetString("notFoundSourceAccount").Value);
        }

        if (sourceAccount.IsActive is false)
        {
            throw new ValidationException(nameof(request.SourceAccountId), _localizer.GetString("sourceAccountIsNotActive").Value);
        }

        if (sourceAccount.CreateDate > request.Date)
        {
            throw new ValidationException(nameof(request.Date), _localizer.GetString("transactionDateIsEarlierOpeningDate").Value);
        }

        if (request.TransactionType != TransactionTypeEnum.Deposit)
        {
            if (!await CanDebitAmountWithoutNegativeBalanceAsync(
                    sourceAccount.AccountDetail.Id,
                    request.Date,
                    request.Amount,
                    cancellationToken))
            {
                throw new ValidationException(nameof(request.Amount), _localizer.GetString("transactionAmountBiggerThanBalance").Value);
            }
        }

        Account? destinationAccount = null;

        if (request.TransactionType == TransactionTypeEnum.Transfer)
        {
            destinationAccount = await _context.Accounts
                .Include(a => a.AccountType)
                .Include(a => a.AccountDetail)
                .FirstOrDefaultAsync(a => a.Id == request.DestinationAccountId, cancellationToken);

            if (destinationAccount is null)
            {
                throw new ValidationException(nameof(request.DestinationAccountId), _localizer.GetString("notFoundDestinationAccount").Value);
            }

            if (destinationAccount.IsActive is false)
            {
                throw new ValidationException(nameof(request.DestinationAccountId), _localizer.GetString("destinationAccountIsNotActive").Value);
            }

            if (destinationAccount.CreateDate > request.Date)
            {
                throw new ValidationException(nameof(request.Date), _localizer.GetString("transactionDateIsEarlierOpeningDate").Value);
            }
        }

        string documentTypeCode =
            request.TransactionType == TransactionTypeEnum.Transfer ? "14" :
                request.TransactionType == TransactionTypeEnum.Deposit ? "12" : "13";

        var fiscalYear = await _context.GetCurrentFiscalYearAsync(cancellationToken);
        var documentType = await _context.GetDocumentTypeByCodeAsync(documentTypeCode, cancellationToken);
        var bankAccountSubsid = await _context.GetBankAccountAsync(cancellationToken);
        var sourceAccountSubsid = await _context.GetAccountSubsidByCodeAsync(sourceAccount.AccountType.Code, cancellationToken);

        var documentBuilder = new AccountingDocumentBuilder(fiscalYear, documentType, request.Date, request.Note);

        _ = request.TransactionType == TransactionTypeEnum.Deposit ?
            documentBuilder.Credit(request.Amount, sourceAccountSubsid, sourceAccount.AccountDetail) :
            documentBuilder.Debit(request.Amount, sourceAccountSubsid, sourceAccount.AccountDetail);

        // Add the destination account if the transaction type is Transfer
        if (destinationAccount is not null)
        {
            var destinationAccountSubsid = await _context.GetAccountSubsidByCodeAsync(destinationAccount.AccountType.Code, cancellationToken);

            _ = request.TransactionType == TransactionTypeEnum.Deposit ?
                documentBuilder.Debit(request.Amount, destinationAccountSubsid, destinationAccount.AccountDetail) :
                documentBuilder.Credit(request.Amount, destinationAccountSubsid, destinationAccount.AccountDetail);
        }
        else
        {
            _ = request.TransactionType == TransactionTypeEnum.Deposit ?
                documentBuilder.Debit(request.Amount, bankAccountSubsid) :
                documentBuilder.Credit(request.Amount, bankAccountSubsid);
        }

        var documentToAdd = documentBuilder.Build();

        var validation = _documentValidator.ValidateDocument(documentToAdd);
        if (!validation.IsValid)
        {
            throw new ErrorException(validation.ErrorMessage);
        }

        _context.Documents.Add(documentToAdd);

        await _context.SaveChangesAsync(cancellationToken);

        return new AccountTransactionGetDto
        {
            Id = documentToAdd.DocumentItems.First(di => di.AccountDetailId == sourceAccount.AccountDetail.Id).Id,
            Code = documentToAdd.Code,
            Credit = documentToAdd.DocumentItems.Where(di => di.AccountDetailId == sourceAccount.AccountDetail.Id).Sum(di => di.Credit),
            Debit = documentToAdd.DocumentItems.Where(di => di.AccountDetailId == sourceAccount.AccountDetail.Id).Sum(di => di.Debit),
            Date = documentToAdd.Date,
            Note = documentToAdd.Note,
        };
    }

    private async Task<bool> CanDebitAmountWithoutNegativeBalanceAsync(
        int accountDetailId,
        DateTimeOffset transactionDate,
        decimal amount,
        CancellationToken cancellationToken)
    {
        var balanceAtTransactionDate = await _context.DocumentArticles
            .AsNoTracking()
            .Where(article =>
                article.AccountDetailId == accountDetailId &&
                article.Document.Date <= transactionDate)
            .SumAsync(article => article.Credit - article.Debit, cancellationToken);

        if (balanceAtTransactionDate < amount)
        {
            return false;
        }

        var projectedBalance = balanceAtTransactionDate - amount;
        var futureBalanceChanges = await _context.DocumentArticles
            .AsNoTracking()
            .Where(article =>
                article.AccountDetailId == accountDetailId &&
                article.Document.Date > transactionDate)
            .GroupBy(article => article.Document.Date)
            .OrderBy(group => group.Key)
            .Select(group => group.Sum(article => article.Credit - article.Debit))
            .ToListAsync(cancellationToken);

        foreach (var balanceChange in futureBalanceChanges)
        {
            projectedBalance += balanceChange;
            if (projectedBalance < 0)
            {
                return false;
            }
        }

        return true;
    }
}