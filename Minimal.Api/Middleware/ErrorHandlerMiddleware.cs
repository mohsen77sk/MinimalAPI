using Minimal.Api.Exceptions;

namespace Minimal.Api.Middleware;

public class ErrorHandlerMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorHandlerMiddleware> _logger;

    public ErrorHandlerMiddleware(RequestDelegate next, ILogger<ErrorHandlerMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task Invoke(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception error)
        {
            if (context.Response.HasStarted)
            {
                _logger.LogError(error, "An exception occurred after the response started.");
                throw;
            }

            var response = context.Response;
            response.Clear();
            response.ContentType = "application/json";

            switch (error)
            {
                case ValidationException e:
                    response.StatusCode = StatusCodes.Status400BadRequest;
                    await response.WriteAsJsonAsync(new { message = e.Message, errors = e.Errors });
                    break;
                case ErrorException e:
                    response.StatusCode = StatusCodes.Status400BadRequest;
                    await response.WriteAsJsonAsync(new { message = e.Message });
                    break;
                case NotFoundException e:
                    response.StatusCode = StatusCodes.Status404NotFound;
                    await response.WriteAsJsonAsync(new { message = e.Message });
                    break;
                default:
                    _logger.LogError(error, "An unhandled exception occurred while processing the request.");
                    response.StatusCode = StatusCodes.Status500InternalServerError;
                    await response.WriteAsJsonAsync(new { message = "An unexpected error occurred." });
                    break;
            }
        }
    }
}
