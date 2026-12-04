using MediatR;
using Minimal.Api.Contracts;

namespace Minimal.Api.Features.BankAccounts.Commands;

public class DeleteBankAccount : IRequest<Unit>, ITransactionalRequest
{
    public int Id { get; set; }
}