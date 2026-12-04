using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Santa.Api;

public sealed class GlobalExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title) = exception switch
        {
            DrawException => (StatusCodes.Status422UnprocessableEntity, "Жеребьёвка невозможна"),
            UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, "Требуется авторизация"),
            KeyNotFoundException => (StatusCodes.Status404NotFound, "Не найдено"),
            InvalidOperationException => (StatusCodes.Status409Conflict, "Операция недоступна"),
            ArgumentException => (StatusCodes.Status400BadRequest, "Некорректный запрос"),
            _ => (StatusCodes.Status500InternalServerError, "Внутренняя ошибка")
        };
        httpContext.Response.StatusCode = status;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails { Status = status, Title = title, Detail = status < 500 ? exception.Message : null }
        });
    }
}
