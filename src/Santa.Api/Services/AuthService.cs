using Microsoft.AspNetCore.Identity;
using System.ComponentModel.DataAnnotations;
using Santa.Api.Contracts;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace Santa.Api.Services;

public sealed class AuthService(
    SantaDbContext dbContext,
    IPasswordHasher<UserAccount> passwordHasher,
    JwtTokenService tokenService)
{
    public async Task<AuthResponse> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        var email = NormalizeEmail(request.Email);
        var displayName = request.DisplayName.Trim();
        if (displayName.Length < 2)
        {
            throw new ArgumentException("Укажите имя длиной от 2 до 80 символов.");
        }

        if (await dbContext.UserAccounts.AnyAsync(user => user.Email == email, cancellationToken))
        {
            throw new InvalidOperationException("Аккаунт с таким email уже существует.");
        }

        var user = new UserAccount
        {
            Email = email,
            DisplayName = displayName
        };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        dbContext.UserAccounts.Add(user);
        await dbContext.SaveChangesAsync(cancellationToken);

        return tokenService.CreateResponse(user);
    }

    public async Task<AuthResponse> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var email = NormalizeEmail(request.Email);
        var user = await dbContext.UserAccounts.SingleOrDefaultAsync(
            account => account.Email == email,
            cancellationToken);

        if (user is null)
        {
            throw new UnauthorizedAccessException("Неверный email или пароль.");
        }

        var verificationResult = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verificationResult == PasswordVerificationResult.Failed)
        {
            throw new UnauthorizedAccessException("Неверный email или пароль.");
        }

        if (verificationResult == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return tokenService.CreateResponse(user);
    }

    public async Task<UserProfileResponse> GetProfile(Guid userId, CancellationToken cancellationToken)
    {
        var user = await dbContext.UserAccounts
            .Where(account => account.Id == userId)
            .Select(account => new UserProfileResponse(account.Id, account.Email, account.DisplayName, account.AvatarUrl))
            .SingleOrDefaultAsync(cancellationToken);

        return user ?? throw new UnauthorizedAccessException("Аккаунт не найден.");
    }

    private static string NormalizeEmail(string? email)
    {
        var normalizedEmail = email?.Trim();
        if (string.IsNullOrEmpty(normalizedEmail)
            || normalizedEmail.Length > 254
            || !IsValidEmail(normalizedEmail))
        {
            throw new ArgumentException("Введите корректный email, например name@example.com.");
        }

        return normalizedEmail.ToLowerInvariant();
    }

    private static bool IsValidEmail(string email)
    {
        if (!new EmailAddressAttribute().IsValid(email))
        {
            return false;
        }

        var domain = email[(email.LastIndexOf('@') + 1)..];
        var labels = domain.Split('.');
        return labels.Length > 1
            && labels.All(label => label.Length is > 0 and <= 63
                && label[0] != '-'
                && label[^1] != '-');
    }

    public async Task<UserProfileResponse> UpdateProfile(
        Guid userId,
        UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        var displayName = request.DisplayName?.Trim();
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length is < 2 or > 80)
        {
            throw new ArgumentException("Укажите имя длиной от 2 до 80 символов.");
        }

        var avatarUrl = string.IsNullOrWhiteSpace(request.AvatarUrl) ? null : request.AvatarUrl.Trim();
        if (avatarUrl is not null
            && (avatarUrl.Length > 2048
                || !Uri.TryCreate(avatarUrl, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            throw new ArgumentException("Укажите корректный HTTP- или HTTPS-адрес аватара.");
        }

        var account = await dbContext.UserAccounts.SingleOrDefaultAsync(
            user => user.Id == userId,
            cancellationToken)
            ?? throw new UnauthorizedAccessException("Аккаунт не найден.");

        account.DisplayName = displayName;
        account.AvatarUrl = avatarUrl;
        var groupMembers = await dbContext.GroupMembers
            .Where(member => member.UserId == userId)
            .ToListAsync(cancellationToken);
        foreach (var member in groupMembers)
        {
            member.DisplayName = displayName;
            member.AvatarUrl = avatarUrl;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new UserProfileResponse(account.Id, account.Email, account.DisplayName, account.AvatarUrl);
    }
}

public sealed class JwtTokenService(
    SymmetricSecurityKey signingKey,
    string issuer,
    string audience)
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(12);

    public AuthResponse CreateResponse(UserAccount user)
    {
        var expiresAtUtc = DateTime.UtcNow.Add(TokenLifetime);
        var token = new JwtSecurityToken(
            issuer,
            audience,
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Name, user.DisplayName)
            ],
            expires: expiresAtUtc,
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));

        return new AuthResponse(
            new JwtSecurityTokenHandler().WriteToken(token),
            expiresAtUtc,
            new UserProfileResponse(user.Id, user.Email, user.DisplayName, user.AvatarUrl));
    }
}
