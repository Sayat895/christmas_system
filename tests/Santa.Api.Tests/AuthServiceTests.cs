using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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
    public async Task TelegramRegistration_WebLoginExchangeAndLockoutProtection_Work()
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

        var registration = await authService.RegisterTelegram(
            new TelegramRegisterRequest(123456789, "Телеграм Санта"),
            CancellationToken.None);

        Assert.True(registration.User.TelegramLinked);
        Assert.True(registration.User.IsTelegramOnly);
        Assert.Equal("Телеграм Санта", registration.User.DisplayName);
        Assert.NotNull(registration.WebLoginCode);

        var exchanged = await authService.ExchangeTelegramWebLogin(
            new TelegramWebLoginRequest(registration.WebLoginCode!),
            CancellationToken.None);
        Assert.Equal(registration.User.Id, exchanged.User.Id);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            authService.ExchangeTelegramWebLogin(
                new TelegramWebLoginRequest(registration.WebLoginCode!),
                CancellationToken.None));

        var login = await authService.LoginTelegram(
            new TelegramLoginRequest(123456789),
            CancellationToken.None);
        Assert.Equal(registration.User.Id, login.User.Id);
        Assert.NotNull(login.WebLoginCode);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            authService.UnlinkTelegram(registration.User.Id, CancellationToken.None));
    }

    [Fact]
    public async Task TelegramLink_FromWebsiteCreatesDeepLinkAndBindsChat()
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new SantaDbContext(options);
        var signingKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes("unit-test-signing-key-with-at-least-32-bytes"));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Telegram:Username"] = "@BotMisterySantaBot"
            })
            .Build();
        var authService = new AuthService(
            dbContext,
            new PasswordHasher<UserAccount>(),
            new JwtTokenService(signingKey, "Santa.Api", "Santa.Web"),
            configuration);
        var account = new UserAccount
        {
            Email = "link@example.com",
            DisplayName = "Связанный пользователь",
            PasswordHash = "test"
        };
        dbContext.UserAccounts.Add(account);
        await dbContext.SaveChangesAsync();

        var link = await authService.CreateTelegramLinkCode(account.Id, CancellationToken.None);

        Assert.Equal("BotMisterySantaBot", link.BotUsername);
        Assert.Contains(link.Code, link.DeepLink);
        Assert.StartsWith("https://t.me/BotMisterySantaBot?start=", link.DeepLink);

        var linked = await authService.LinkTelegram(
            new TelegramLinkRequest(987654321, link.Code),
            CancellationToken.None);

        Assert.True(linked.User.TelegramLinked);
        Assert.Equal(account.Id, linked.User.Id);
        await authService.UnlinkTelegram(account.Id, CancellationToken.None);
        var updatedAccount = await dbContext.UserAccounts.FindAsync(account.Id);
        Assert.Null(updatedAccount?.TelegramChatId);
    }

    [Fact]
    public async Task RegisterTelegram_ExistingAccountMustUseLoginInsteadOfChangingItsName()
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new SantaDbContext(options);
        var account = new UserAccount
        {
            Email = "telegram-123456789@telegram.local",
            DisplayName = "Исходное имя",
            TelegramChatId = 123456789,
            IsTelegramOnly = true,
            PasswordHash = "not-used"
        };
        dbContext.UserAccounts.Add(account);
        await dbContext.SaveChangesAsync();
        var service = new AuthService(
            dbContext,
            new PasswordHasher<UserAccount>(),
            new JwtTokenService(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes("unit-test-signing-key-with-at-least-32-bytes")),
                "Santa.Api",
                "Santa.Web"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RegisterTelegram(
            new TelegramRegisterRequest(123456789, "Новое имя"),
            CancellationToken.None));

        Assert.Contains("Войти на сайт", exception.Message);
        Assert.Equal("Исходное имя", (await dbContext.UserAccounts.SingleAsync()).DisplayName);
    }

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

    [Fact]
    public async Task UpdateProfile_UpdatesExistingGroupMemberNamesAndAvatars()
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new SantaDbContext(options);
        var user = new UserAccount { Email = "santa@example.com", DisplayName = "Снегурочка" };
        var firstGroup = new SantaGroup();
        var secondGroup = new SantaGroup();
        firstGroup.Members.Add(new GroupMember { UserId = user.Id, DisplayName = user.DisplayName });
        secondGroup.Members.Add(new GroupMember { UserId = user.Id, DisplayName = user.DisplayName });
        dbContext.AddRange(user, firstGroup, secondGroup);
        await dbContext.SaveChangesAsync();

        var authService = new AuthService(
            dbContext,
            new PasswordHasher<UserAccount>(),
            new JwtTokenService(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes("unit-test-signing-key-with-at-least-32-bytes")),
                "Santa.Api",
                "Santa.Web"));

        var profile = await authService.UpdateProfile(
            user.Id,
            new UpdateProfileRequest("  Снегурочка Новая  ", "https://example.com/avatar.png"),
            CancellationToken.None);

        Assert.Equal("Снегурочка Новая", profile.DisplayName);
        Assert.Equal("https://example.com/avatar.png", profile.AvatarUrl);
        var members = await dbContext.GroupMembers.Where(member => member.UserId == user.Id).ToListAsync();
        Assert.All(members, member =>
        {
            Assert.Equal(profile.DisplayName, member.DisplayName);
            Assert.Equal(profile.AvatarUrl, member.AvatarUrl);
        });
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("not-a-url")]
    public async Task UpdateProfile_RejectsUnsafeAvatarUrls(string avatarUrl)
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new SantaDbContext(options);
        var user = new UserAccount { Email = "santa@example.com", DisplayName = "Снегурочка" };
        dbContext.UserAccounts.Add(user);
        await dbContext.SaveChangesAsync();
        var authService = new AuthService(
            dbContext,
            new PasswordHasher<UserAccount>(),
            new JwtTokenService(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes("unit-test-signing-key-with-at-least-32-bytes")),
                "Santa.Api",
                "Santa.Web"));

        await Assert.ThrowsAsync<ArgumentException>(() => authService.UpdateProfile(
            user.Id,
            new UpdateProfileRequest("Снегурочка", avatarUrl),
            CancellationToken.None));
    }
}
