using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Portfolio.Application;

namespace Portfolio.Api;

/// <summary>Turns exceptions into problem responses. Unexpected errors only expose a reference number.</summary>
public class ErrorHandler(IProblemDetailsService problems, ILogger<ErrorHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, title) = exception switch
        {
            RuleException { Kind: RuleError.NotFound } e => (404, e.Message),
            RuleException { Kind: RuleError.Conflict } e => (409, e.Message),
            RuleException { Kind: RuleError.Forbidden } e => (403, e.Message),
            RuleException { Kind: RuleError.Unavailable } e => (503, e.Message),
            RuleException e => (400, e.Message),
            AntiforgeryValidationException => (400, "Your session changed. Reload the page and try again."),
            BadHttpRequestException e => (e.StatusCode, "The request is not valid."),
            _ => (500, "Something went wrong. Mention the reference when you report this."),
        };
        if (status == 500) logger.LogError(exception, "Unhandled error");
        context.Response.StatusCode = status;
        return await problems.TryWriteAsync(new() { HttpContext = context, ProblemDetails = { Status = status, Title = title } });
    }
}
