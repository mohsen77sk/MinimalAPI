using MediatR;
using Minimal.Api.Contracts;
using Minimal.Api.Features.People.Models;
using Minimal.Domain;

namespace Minimal.Api.Features.People.Commands;

public class UpdatePerson : IRequest<PersonGetDto>, ITransactionalRequest
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string NationalCode { get; set; } = string.Empty;
    public DateTimeOffset? Birthday { get; set; }
    public GenderEnum Gender { get; set; }
    public string Note { get; set; } = string.Empty;
}