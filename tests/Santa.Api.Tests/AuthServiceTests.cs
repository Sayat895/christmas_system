using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Santa.Api.Contracts;
using Santa.Api.Data;
using Santa.Api.Domain;
using Santa.Api.Services;

namespace Santa.Api.Tests;

public sealed class AuthServiceTests
{
    [Fact]
    public void JwtTokenService_CreatesTokenWithUserIdentityAndExpiry()
    {
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("unit-test-signing-key-with-at-least-32-bytes"));
        var tokenService = new JwtTokenService(signingKey, "Santa.Api", "Santa.Web");
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            Email = "santa@example.com",
            DisplayName = "Снегурочка"
        };

        var response = tokenService.CreateResponse(user);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken);

        Assert.Equal(user.Id.ToString(), token.Claims.Single(claim => claim.Type == ClaimTypes.NameIdentifier).Value);
        Assert.Equal(user.Email, token.Claims.Single(claim => claim.Type == ClaimTypes.Email).Value);
        Assert.Equal(user.DisplayName, token.Claims.Single(claim => claim.Type == ClaimTypes.Name).Value);
        Assert.Equal("Santa.Api", token.Issuer);
        Assert.Contains("Santa.Web", token.Audiences);
        Assert.True(response.ExpiresAtUtc > DateTime.UtcNow);
    }

    [Fact]
    public void PasswordHasher_VerifiesCorrectPasswordAndRejectsIncorrectPassword()
    {
        var user = new UserAccount { Email = "santa@example.com" };
        var passwordHasher = new PasswordHasher<UserAccount>();
        var passwordHash = passwordHasher.HashPassword(user, "correct horse battery staple");

        Assert.Equal(
            PasswordVerificationResult.Success,
            passwordHasher.VerifyHashedPassword(user, passwordHash, "correct horse battery staple"));
        Assert.Equal(
            PasswordVerificationResult.Failed,
            passwordHasher.VerifyHashedPassword(user, passwordHash, "wrong password"));
        Assert.NotEqual("correct horse battery staple", passwordHash);
    }

    [Fact]
    public async Task Login_NormalizesEmailAndRejectsAnIncorrectPassword()
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new SantaDbContext(options);
        var passwordHasher = new PasswordHasher<UserAccount>();
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("unit-test-signing-key-with-at-least-32-bytes"));
        var authService = new AuthService(
            dbContext,
            passwordHasher,
            new JwtTokenService(signingKey, "Santa.Api", "Santa.Web"));

        await authService.Register(
            new RegisterRequest("SANTA@example.com", " Снегурочка ", "correct horse battery staple"),
            CancellationToken.None);

        var login = await authService.Login(
            new LoginRequest("santa@example.com", "correct horse battery staple"),
            CancellationToken.None);

        Assert.Equal("santa@example.com", login.User.Email);
        Assert.Equal(
            "Снегурочка",
            login.User.DisplayName);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            authService.Login(
                new LoginRequest("santa@example.com", "incorrect password"),
                CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("name@")]
    [InlineData("name@example..com")]
    public async Task Register_RejectsMalformedEmail(string email)
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new SantaDbContext(options);
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("unit-test-signing-key-with-at-least-32-bytes"));
        var authService = new AuthService(
            dbContext,
            new PasswordHasher<UserAccount>(),
            new JwtTokenService(signingKey, "Santa.Api", "Santa.Web"));

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            authService.Register(
                new RegisterRequest(email, "Снегурочка", "correct horse battery staple"),
                CancellationToken.None));

        Assert.Contains("корректный email", exception.Message);
        Assert.Empty(await dbContext.UserAccounts.ToListAsync());
    }
}
