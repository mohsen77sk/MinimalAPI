using MediatR;
using Minimal.Api.Contracts;
using Minimal.DataAccess;

namespace Minimal.Api.Behaviors;

public class TransactionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    private readonly ApplicationDbContext _context;
    private readonly ILogger<TransactionBehavior<TRequest, TResponse>> _logger;

    public TransactionBehavior(ApplicationDbContext context, ILogger<TransactionBehavior<TRequest, TResponse>> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is not ITransactionalRequest)
        {
            return await next();
        }

        try
        {
            await _context.BeginTransactionAsync(cancellationToken);
            var response = await next();
            await _context.CommitTransactionAsync(cancellationToken);

            return response;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Request {Request} failed. Rolling back the transaction.", request);
            await _context.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }
}