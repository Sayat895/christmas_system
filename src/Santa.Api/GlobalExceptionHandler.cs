using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Santa.Api;

public sealed class GlobalExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (statusCode, title) = exception switch
        {
            DrawException => (StatusCodes.Status422UnprocessableEntity, "Жеребьёвка невозможна"),
            UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, "Требуется авторизация"),
            ForbiddenAccessException => (StatusCodes.Status403Forbidden, "Недостаточно прав"),
            KeyNotFoundException => (StatusCodes.Status404NotFound, "Не найдено"),
            InvalidOperationException => (StatusCodes.Status409Conflict, "Операция недоступна"),
            ArgumentException => (StatusCodes.Status400BadRequest, "Некорректный запрос"),
            _ => (StatusCodes.Status500InternalServerError, "Внутренняя ошибка")
        };

        httpContext.Response.StatusCode = statusCode;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = statusCode,
                Title = title,
                Detail = statusCode < StatusCodes.Status500InternalServerError ? exception.Message : null
            }
        });
    }
}
