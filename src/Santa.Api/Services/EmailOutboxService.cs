using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Santa.Api.Services;

public interface IEmailSender
{
    bool IsConfigured { get; }

    Task Send(string recipient, string subject, string body, CancellationToken cancellationToken);
}

public sealed class SmtpEmailSender : IEmailSender
{
    private readonly EmailSettings? settings;

    public SmtpEmailSender(IConfiguration configuration)
    {
        var host = configuration["Email:SmtpHost"];
        var fromAddress = configuration["Email:FromAddress"];
        if (string.IsNullOrWhiteSpace(host) && string.IsNullOrWhiteSpace(fromAddress))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromAddress))
        {
            throw new InvalidOperationException("Для SMTP нужно задать и Email:SmtpHost, и Email:FromAddress.");
        }

        if (!MailboxAddress.TryParse(fromAddress, out var parsedFrom))
        {
            throw new InvalidOperationException("Email:FromAddress должен содержать корректный email-адрес.");
        }

        var username = configuration["Email:Username"];
        var password = configuration["Email:Password"];
        if (string.IsNullOrWhiteSpace(username) != string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException("Email:Username и Email:Password нужно задать вместе.");
        }

        var portSetting = configuration["Email:SmtpPort"];
        var port = 587;
        if (!string.IsNullOrWhiteSpace(portSetting)
            && (!int.TryParse(portSetting, out port) || port is < 1 or > 65_535))
        {
            throw new InvalidOperationException("Email:SmtpPort должен быть целым числом от 1 до 65535.");
        }

        var useSslSetting = configuration["Email:UseSsl"];
        if (!string.IsNullOrWhiteSpace(useSslSetting) && !bool.TryParse(useSslSetting, out _))
        {
            throw new InvalidOperationException("Email:UseSsl должен иметь значение true или false.");
        }

        var useSsl = bool.TryParse(useSslSetting, out var parsedUseSsl) && parsedUseSsl;
        settings = new EmailSettings(
            host,
            port,
            username,
            password,
            parsedFrom,
            configuration["Email:FromName"] ?? "Тайный Санта",
            useSsl);
    }

    public bool IsConfigured => settings is not null;

    public async Task Send(string recipient, string subject, string body, CancellationToken cancellationToken)
    {
        if (settings is null)
        {
            throw new InvalidOperationException("SMTP не настроен.");
        }

        try
        {
            var email = new MimeMessage();
            email.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress.Address));
            email.To.Add(MailboxAddress.Parse(recipient));
            email.Subject = subject;
            email.Body = new TextPart("plain") { Text = body };

            using var client = new SmtpClient();
            var socketOptions = settings.UseSsl
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTls;
            await client.ConnectAsync(settings.Host, settings.Port, socketOptions, cancellationToken);
            if (!string.IsNullOrWhiteSpace(settings.Username) && settings.Password is not null)
            {
                await client.AuthenticateAsync(settings.Username, settings.Password, cancellationToken);
            }

            await client.SendAsync(email, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);
        }
        catch (Exception exception) when (exception is SmtpCommandException
            or SmtpProtocolException
            or IOException
            or SocketException
            or MailKit.Security.AuthenticationException
            or System.Security.Authentication.AuthenticationException)
        {
            throw new EmailDeliveryException("SMTP-сервер не принял письмо.", exception);
        }
    }

    private sealed record EmailSettings(
        string Host,
        int Port,
        string? Username,
        string? Password,
        MailboxAddress FromAddress,
        string FromName,
        bool UseSsl);
}

public sealed class EmailDeliveryException(string message, Exception innerException) : Exception(message, innerException);

public sealed class EmailOutboxService(
    SantaDbContext santaDbContext,
    IEmailSender emailSender,
    ILogger<EmailOutboxService> logger)
{
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromHours(1)
    ];

    public async Task SendPending(CancellationToken cancellationToken)
    {
        if (!emailSender.IsConfigured)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var pendingEmails = await santaDbContext.EmailOutboxMessages
            .Where(email => email.SentAtUtc == null && email.NextAttemptAtUtc <= now)
            .OrderBy(email => email.CreatedAtUtc)
            .Take(20)
            .ToListAsync(cancellationToken);

        foreach (var email in pendingEmails)
        {
            try
            {
                await emailSender.Send(email.RecipientEmail, email.Subject, email.Body, cancellationToken);
                email.SentAtUtc = DateTime.UtcNow;
                email.LastError = null;
            }
            catch (EmailDeliveryException exception)
            {
                email.AttemptCount++;
                var retryDelay = RetryDelays[Math.Min(email.AttemptCount - 1, RetryDelays.Length - 1)];
                email.NextAttemptAtUtc = DateTime.UtcNow.Add(retryDelay);
                email.LastError = exception.Message[..Math.Min(exception.Message.Length, 1_000)];
                logger.LogWarning(
                    exception,
                    "Email outbox message {EmailId} could not be delivered; attempt {AttemptCount}",
                    email.Id,
                    email.AttemptCount);
            }
        }

        await santaDbContext.SaveChangesAsync(cancellationToken);
    }
}
