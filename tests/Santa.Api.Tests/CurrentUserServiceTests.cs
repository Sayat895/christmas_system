using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class CurrentUserServiceTests
{
    [Fact]
    public void UserId_ReturnsTheNameIdentifierClaim()
    {
        var userId = Guid.NewGuid();
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId.ToString())],
                authenticationType: "test"))
        };
        var currentUserService = new CurrentUserService(new HttpContextAccessor { HttpContext = httpContext });

        Assert.Equal(userId, currentUserService.UserId);
    }

    [Fact]
    public void UserId_RequiresAnAuthenticatedUserClaim()
    {
        var currentUserService = new CurrentUserService(new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext()
        });

        Assert.Throws<UnauthorizedAccessException>(() => currentUserService.UserId);
    }
}
