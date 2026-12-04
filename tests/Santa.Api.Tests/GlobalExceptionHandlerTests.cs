using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Santa.Api;
using Santa.Api.Domain;

namespace Santa.Api.Tests;

public sealed class GlobalExceptionHandlerTests
{
    [Theory]
    [InlineData(typeof(UnauthorizedAccessException), StatusCodes.Status401Unauthorized)]
    [InlineData(typeof(ForbiddenAccessException), StatusCodes.Status403Forbidden)]
    [InlineData(typeof(DrawException), StatusCodes.Status422UnprocessableEntity)]
    public async Task TryHandleAsync_UsesTheExpectedStatusCode(Type exceptionType, int expectedStatusCode)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddProblemDetails();
        using var serviceProvider = services.BuildServiceProvider();
        var problemDetailsService = serviceProvider.GetRequiredService<IProblemDetailsService>();
        var exception = (Exception)Activator.CreateInstance(exceptionType, "Test failure")!;
        var httpContext = new DefaultHttpContext
        {
            RequestServices = serviceProvider,
            Response = { Body = new MemoryStream() }
        };
        var exceptionHandler = new GlobalExceptionHandler(problemDetailsService);

        var handled = await exceptionHandler.TryHandleAsync(httpContext, exception, CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(expectedStatusCode, httpContext.Response.StatusCode);
    }
}
