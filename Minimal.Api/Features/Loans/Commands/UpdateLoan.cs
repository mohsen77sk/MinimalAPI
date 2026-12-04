using MediatR;
using Minimal.Api.Contracts;
using Minimal.Api.Features.Loans.Models;

namespace Minimal.Api.Features.Loans.Commands;

public class UpdateLoan : IRequest<LoanGetDto>, ITransactionalRequest
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public string Note { get; set; } = string.Empty;
}