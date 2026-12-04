using MediatR;
using Minimal.Api.Contracts;
using Minimal.Api.Features.AccountTransactions.Models;

namespace Minimal.Api.Features.AccountTransactions.Commands;

public class CreateAccountTransaction : IRequest<AccountTransactionGetDto>, ITransactionalRequest
{
    public int SourceAccountId { get; set; }
    public int? DestinationAccountId { get; set; }
    public TransactionTypeEnum TransactionType { get; set; }
    public DateTimeOffset Date { get; set; }
    public decimal Amount { get; set; }
    public string Note { get; set; } = string.Empty;
}