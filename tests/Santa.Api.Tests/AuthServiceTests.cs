using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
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
}
