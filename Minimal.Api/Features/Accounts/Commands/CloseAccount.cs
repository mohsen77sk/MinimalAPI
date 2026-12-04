using MediatR;
using Minimal.Api.Contracts;
using Minimal.Api.Features.Accounts.Models;

namespace Minimal.Api.Features.Accounts.Commands;

public class CloseAccount : IRequest<AccountGetDto>, ITransactionalRequest
{
    public int Id { get; set; }
    public DateTimeOffset CloseDate { get; set; }
}