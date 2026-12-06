using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;

namespace Santa.Api.Services;

public sealed class AuthService(
    SantaDbContext dbContext,
    IPasswordHasher<UserAccount> passwordHasher,
    JwtTokenService tokenService,
    IConfiguration? configuration = null,
    TelegramBotRuntime? telegramRuntime = null)
{
    private const string WebLoginCodePrefix = "W_";
    private static readonly TimeSpan LinkCodeLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan WebLoginCodeLifetime = TimeSpan.FromMinutes(5);

    public TelegramBotInfoResponse GetTelegramBotInfo()
    {
        var botUsername = ResolveBotUsername();
        var botUrl = botUsername is null ? null : $"https://t.me/{botUsername}";
        return new TelegramBotInfoResponse(botUsername, botUrl);
    }

    public async Task<AuthResponse> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        var email = NormalizeAndValidateEmail(request.Email);
        var displayName = ValidateDisplayName(request.DisplayName);
        ValidatePassword(request.Password);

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
        var email = NormalizeAndValidateEmail(request.Email);
        var user = await dbContext.UserAccounts.SingleOrDefaultAsync(
            account => account.Email == email,
            cancellationToken)
            ?? throw new UnauthorizedAccessException("Неверный email или пароль.");

        if (user.IsTelegramOnly)
        {
            throw new UnauthorizedAccessException("Этот аккаунт создан через Telegram. Войдите через Telegram-бота.");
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
        var isTelegramConfigured = IsTelegramConfigured();
        var profile = await dbContext.UserAccounts
            .AsNoTracking()
            .Where(account => account.Id == userId)
            .Select(account => new UserProfileResponse(
                account.Id,
                account.Email,
                account.DisplayName,
                account.AvatarUrl,
                account.TelegramChatId != null,
                account.IsTelegramOnly,
                isTelegramConfigured))
            .SingleOrDefaultAsync(cancellationToken);

        return profile ?? throw new UnauthorizedAccessException("Аккаунт не найден.");
    }

    public async Task<UserProfileResponse> UpdateProfile(
        Guid userId,
        UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        var displayName = ValidateDisplayName(request.DisplayName);
        var avatarUrl = NormalizeAndValidateAvatarUrl(request.AvatarUrl);

        var account = await dbContext.UserAccounts.SingleOrDefaultAsync(
            user => user.Id == userId,
            cancellationToken)
            ?? throw new UnauthorizedAccessException("Аккаунт не найден.");

        account.DisplayName = displayName;
        account.AvatarUrl = avatarUrl;
        await SyncMemberProfiles(userId, displayName, avatarUrl, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        return ToUserProfileResponse(account);
    }

    public async Task<TelegramLinkCodeResponse> CreateTelegramLinkCode(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(user => user.Id == userId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Аккаунт не найден.");

        var botUsername = ResolveBotUsername();
        if (botUsername is null && !IsTelegramConfigured())
        {
            throw new InvalidOperationException("Telegram-бот ещё не подключён на сервере. Добавьте переменную TELEGRAM_BOT_TOKEN в настройки хостинга.");
        }

        var previousLinkCodes = await dbContext.TelegramLinkCodes
            .Where(item => item.UserId == userId && !item.Code.StartsWith(WebLoginCodePrefix))
            .ToListAsync(cancellationToken);
        dbContext.TelegramLinkCodes.RemoveRange(previousLinkCodes);

        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(5));
        var expiresAtUtc = DateTime.UtcNow.Add(LinkCodeLifetime);
        dbContext.TelegramLinkCodes.Add(new TelegramLinkCode
        {
            Code = code,
            UserId = account.Id,
            ExpiresAtUtc = expiresAtUtc
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        var deepLink = botUsername is null
            ? ""
            : $"https://t.me/{botUsername}?start={Uri.EscapeDataString(code)}";

        return new TelegramLinkCodeResponse(code, expiresAtUtc, botUsername, deepLink);
    }

    public async Task<AuthResponse> LinkTelegram(
        TelegramLinkRequest request,
        CancellationToken cancellationToken)
    {
        var normalizedCode = request.Code?.Trim().ToUpperInvariant() ?? "";
        if (normalizedCode.StartsWith(WebLoginCodePrefix, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Код привязки недействителен.");
        }

        var linkCode = await dbContext.TelegramLinkCodes
            .SingleOrDefaultAsync(item => item.Code == normalizedCode, cancellationToken)
            ?? throw new UnauthorizedAccessException("Код привязки недействителен.");

        if (linkCode.ExpiresAtUtc < DateTime.UtcNow)
        {
            dbContext.TelegramLinkCodes.Remove(linkCode);
            await dbContext.SaveChangesAsync(cancellationToken);
            throw new UnauthorizedAccessException("Срок действия кода привязки истёк.");
        }

        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(user => user.Id == linkCode.UserId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Аккаунт не найден.");

        var existingOwner = await dbContext.UserAccounts
            .SingleOrDefaultAsync(user => user.TelegramChatId == request.TelegramChatId, cancellationToken);
        if (existingOwner is not null && existingOwner.Id != account.Id)
        {
            throw new InvalidOperationException("Этот Telegram уже привязан к другому аккаунту.");
        }

        account.TelegramChatId = request.TelegramChatId;
        dbContext.TelegramLinkCodes.Remove(linkCode);
        await dbContext.SaveChangesAsync(cancellationToken);
        return tokenService.CreateResponse(account);
    }

    public async Task<AuthResponse> RegisterTelegram(
        TelegramRegisterRequest request,
        CancellationToken cancellationToken)
    {
        var displayName = ValidateDisplayName(request.DisplayName);

        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(user => user.TelegramChatId == request.TelegramChatId, cancellationToken);

        if (account is not null)
        {
            account.DisplayName = displayName;
            await SyncMemberProfiles(account.Id, displayName, account.AvatarUrl, cancellationToken);
        }
        else
        {
            account = new UserAccount
            {
                Email = $"telegram-{request.TelegramChatId}@telegram.local",
                DisplayName = displayName,
                TelegramChatId = request.TelegramChatId,
                IsTelegramOnly = true
            };
            account.PasswordHash = passwordHasher.HashPassword(
                account,
                Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
            dbContext.UserAccounts.Add(account);
        }

        var webLoginCode = await IssueOneTimeWebLoginCode(account.Id, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return tokenService.CreateResponse(account, webLoginCode);
    }

    public async Task<AuthResponse> LoginTelegram(
        TelegramLoginRequest request,
        CancellationToken cancellationToken)
    {
        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(user => user.TelegramChatId == request.TelegramChatId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Этот Telegram не привязан к аккаунту.");

        var webLoginCode = await IssueOneTimeWebLoginCode(account.Id, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return tokenService.CreateResponse(account, webLoginCode);
    }

    public async Task<AuthResponse> ExchangeTelegramWebLogin(
        TelegramWebLoginRequest request,
        CancellationToken cancellationToken)
    {
        var normalizedCode = request.Code?.Trim().ToUpperInvariant() ?? "";
        if (!normalizedCode.StartsWith(WebLoginCodePrefix, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Ссылка для входа недействительна или уже использована.");
        }

        var loginCode = await dbContext.TelegramLinkCodes
            .SingleOrDefaultAsync(item => item.Code == normalizedCode, cancellationToken)
            ?? throw new UnauthorizedAccessException("Ссылка для входа недействительна или уже использована.");

        dbContext.TelegramLinkCodes.Remove(loginCode);
        if (loginCode.ExpiresAtUtc < DateTime.UtcNow)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            throw new UnauthorizedAccessException("Срок действия ссылки для входа истёк. Запросите новую команду /login в боте.");
        }

        var account = await dbContext.UserAccounts
            .AsNoTracking()
            .SingleOrDefaultAsync(user => user.Id == loginCode.UserId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Аккаунт не найден.");

        await dbContext.SaveChangesAsync(cancellationToken);
        return tokenService.CreateResponse(account);
    }

    public async Task UnlinkTelegram(Guid userId, CancellationToken cancellationToken)
    {
        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(user => user.Id == userId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Аккаунт не найден.");

        if (account.IsTelegramOnly)
        {
            throw new InvalidOperationException("Нельзя отвязать Telegram от аккаунта, созданного через Telegram.");
        }

        account.TelegramChatId = null;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<string> IssueOneTimeWebLoginCode(Guid userId, CancellationToken cancellationToken)
    {
        var staleLoginCodes = await dbContext.TelegramLinkCodes
            .Where(item => item.UserId == userId && item.Code.StartsWith(WebLoginCodePrefix))
            .ToListAsync(cancellationToken);
        dbContext.TelegramLinkCodes.RemoveRange(staleLoginCodes);

        var code = $"{WebLoginCodePrefix}{Convert.ToHexString(RandomNumberGenerator.GetBytes(7))}";
        dbContext.TelegramLinkCodes.Add(new TelegramLinkCode
        {
            Code = code,
            UserId = userId,
            ExpiresAtUtc = DateTime.UtcNow.Add(WebLoginCodeLifetime)
        });
        return code;
    }

    private async Task SyncMemberProfiles(
        Guid userId,
        string displayName,
        string? avatarUrl,
        CancellationToken cancellationToken)
    {
        var memberships = await dbContext.GroupMembers
            .Where(member => member.UserId == userId)
            .ToListAsync(cancellationToken);
        foreach (var member in memberships)
        {
            member.DisplayName = displayName;
            member.AvatarUrl = avatarUrl;
        }
    }

    private UserProfileResponse ToUserProfileResponse(UserAccount account) =>
        new(
            account.Id,
            account.Email,
            account.DisplayName,
            account.AvatarUrl,
            account.TelegramChatId != null,
            account.IsTelegramOnly,
            IsTelegramConfigured());

    private string? ResolveBotUsername() =>
        telegramRuntime?.ResolvedBotUsername
        ?? TelegramBotRuntime.NormalizeUsername(
            configuration?["TELEGRAM_BOT_USERNAME"] ?? configuration?["Telegram:Username"]);

    private bool IsTelegramConfigured() =>
        ResolveBotUsername() is not null
        || !string.IsNullOrWhiteSpace(telegramRuntime?.BotToken)
        || !string.IsNullOrWhiteSpace(configuration?["TELEGRAM_BOT_TOKEN"])
        || !string.IsNullOrWhiteSpace(configuration?["Telegram:BotToken"]);

    private static string NormalizeAndValidateEmail(string? rawEmail)
    {
        var normalized = rawEmail?.Trim();
        if (string.IsNullOrEmpty(normalized)
            || normalized.Length > 254
            || !HasValidEmailStructure(normalized))
        {
            throw new ArgumentException("Введите корректный email, например name@example.com.");
        }

        return normalized.ToLowerInvariant();
    }

    // EmailAddressAttribute пропускает домены без точки и пустые метки вроде example..com, поэтому проверяем DNS-метки отдельно.
    private static bool HasValidEmailStructure(string email)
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

    private static string ValidateDisplayName(string? rawDisplayName)
    {
        var displayName = rawDisplayName?.Trim();
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length is < 2 or > 80)
        {
            throw new ArgumentException("Укажите имя длиной от 2 до 80 символов.");
        }

        return displayName;
    }

    private static void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length is < 10 or > 128)
        {
            throw new ArgumentException("Пароль должен содержать от 10 до 128 символов.");
        }
    }

    private static string? NormalizeAndValidateAvatarUrl(string? rawAvatarUrl)
    {
        if (string.IsNullOrWhiteSpace(rawAvatarUrl))
        {
            return null;
        }

        var trimmed = rawAvatarUrl.Trim();
        if (trimmed.Length > 2_048
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Укажите корректный HTTP- или HTTPS-адрес аватара.");
        }

        return trimmed;
    }
}

public sealed class JwtTokenService(
    SymmetricSecurityKey signingKey,
    string issuer,
    string audience)
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(12);

    public AuthResponse CreateResponse(UserAccount user, string? webLoginCode = null)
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
            new UserProfileResponse(
                user.Id,
                user.Email,
                user.DisplayName,
                user.AvatarUrl,
                user.TelegramChatId != null,
                user.IsTelegramOnly),
            webLoginCode);
    }
}
