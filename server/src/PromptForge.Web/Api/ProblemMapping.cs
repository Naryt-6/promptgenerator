using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PromptForge.Core.Domain;

namespace PromptForge.Web.Api;

/// <summary>Maps domain exceptions to RFC 9457 problem responses with a stable machine-readable code.</summary>
public sealed partial class PromptForgeExceptionHandler(
    IProblemDetailsService problems,
    ILogger<PromptForgeExceptionHandler> logger) : IExceptionHandler
{
    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not PromptForgeException ex)
        {
            if (exception is BadHttpRequestException bad)
            {
                return await WriteAsync(context, exception, StatusCodes.Status400BadRequest, "Invalid request", bad.Message, "bad_request");
            }

            return false;
        }

        var status = StatusFor(ex);
        if (status >= 500)
        {
            LogServerError(logger, ex.Code, ex);
        }

        return await WriteAsync(context, ex, status, TitleFor(ex), ex.Message, ex.Code);
    }

    internal static int StatusFor(PromptForgeException ex) => ex switch
    {
        SessionNotFoundException => StatusCodes.Status404NotFound,
        PromptValidationException => StatusCodes.Status400BadRequest,
        ClarificationIncompleteException => StatusCodes.Status400BadRequest,
        ClarificationRequiredException => StatusCodes.Status409Conflict,
        AssumptionApprovalRequiredException => StatusCodes.Status409Conflict,
        ExternalPermissionRequiredException => StatusCodes.Status409Conflict,
        PromptRefusedException => StatusCodes.Status422UnprocessableEntity,
        IntelligenceUnavailableException => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    };

    private static string TitleFor(PromptForgeException ex) => ex switch
    {
        SessionNotFoundException => "Session not found",
        PromptValidationException => "Invalid prompt",
        ClarificationIncompleteException => "Answers incomplete",
        ClarificationRequiredException => "Clarification required",
        AssumptionApprovalRequiredException => "Assumption approval required",
        ExternalPermissionRequiredException => "External source permission required",
        PromptRefusedException => "Prompt declined",
        IntelligenceUnavailableException => "Language model unavailable",
        _ => "Unexpected error",
    };

    private async ValueTask<bool> WriteAsync(HttpContext context, Exception ex, int status, string title, string detail, string code)
    {
        context.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        problem.Extensions["code"] = code;

        switch (ex)
        {
            case ClarificationRequiredException c:
                problem.Extensions["unresolved"] = c.Unresolved;
                break;
            case ClarificationIncompleteException c:
                problem.Extensions["missingQuestionIds"] = c.MissingQuestionIds;
                break;
            case AssumptionApprovalRequiredException a:
                problem.Extensions["assumptions"] = a.Assumptions;
                break;
            case ExternalPermissionRequiredException e:
                problem.Extensions["reason"] = e.Reason;
                break;
            case PromptForgeException { Details.Count: > 0 } p:
                problem.Extensions["details"] = p.Details;
                break;
        }

        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem, Exception = ex });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Request failed with {Code}")]
    private static partial void LogServerError(ILogger logger, string code, Exception exception);
}
