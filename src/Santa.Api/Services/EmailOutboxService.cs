using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Santa.Api.Services;

public interface IEmailSender
{
    bool IsConfigured { get; }

    Task Send(string recipientEmail, string subject, string body, CancellationToken cancellationToken);
}

public sealed class SmtpEmailSender(IConfiguration configuration) : IEmailSender
{
    private readonly SmtpSettings? settings = ParseSettings(configuration);

    public bool IsConfigured => settings is not null;

    public async Task Send(string recipientEmail, string subject, string body, CancellationToken cancellationToken)
    {
        if (settings is null)
        {
            throw new InvalidOperationException("SMTP не настроен.");
        }

        var message = BuildMimeMessage(settings, recipientEmail, subject, body);

        try
        {
            using var client = new SmtpClient();
            var socketOptions = settings.UseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            await client.ConnectAsync(settings.Host, settings.Port, socketOptions, cancellationToken);

            if (!string.IsNullOrWhiteSpace(settings.Username) && settings.Password is not null)
            {
                await client.AuthenticateAsync(settings.Username, settings.Password, cancellationToken);
            }

            await client.SendAsync(message, cancellationToken);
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

    private static MimeMessage BuildMimeMessage(SmtpSettings settings, string recipientEmail, string subject, string body)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress.Address));
        message.To.Add(MailboxAddress.Parse(recipientEmail));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };
        return message;
    }

    private static SmtpSettings? ParseSettings(IConfiguration configuration)
    {
        var host = configuration["Email:SmtpHost"];
        var fromAddress = configuration["Email:FromAddress"];
        if (string.IsNullOrWhiteSpace(host) && string.IsNullOrWhiteSpace(fromAddress))
        {
            return null;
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

        var port = ParsePort(configuration["Email:SmtpPort"]);
        var useSsl = ParseUseSsl(configuration["Email:UseSsl"]);
        var fromName = configuration["Email:FromName"] ?? "Тайный Санта";

        return new SmtpSettings(host, port, username, password, parsedFrom, fromName, useSsl);
    }

    private static int ParsePort(string? rawPort)
    {
        if (string.IsNullOrWhiteSpace(rawPort))
        {
            return 587;
        }

        if (!int.TryParse(rawPort, out var port) || port is < 1 or > 65_535)
        {
            throw new InvalidOperationException("Email:SmtpPort должен быть целым числом от 1 до 65535.");
        }

        return port;
    }

    private static bool ParseUseSsl(string? rawUseSsl)
    {
        if (string.IsNullOrWhiteSpace(rawUseSsl))
        {
            return false;
        }

        if (!bool.TryParse(rawUseSsl, out var useSsl))
        {
            throw new InvalidOperationException("Email:UseSsl должен иметь значение true или false.");
        }

        return useSsl;
    }

    private sealed record SmtpSettings(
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
    SantaDbContext dbContext,
    IEmailSender emailSender,
    ILogger<EmailOutboxService> logger)
{
    private const int BatchSize = 20;
    private const int MaxStoredErrorLength = 1_000;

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

        var nowUtc = DateTime.UtcNow;
        var pendingEmails = await dbContext.EmailOutboxMessages
            .Where(email => email.SentAtUtc == null && email.NextAttemptAtUtc <= nowUtc)
            .OrderBy(email => email.CreatedAtUtc)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        if (pendingEmails.Count == 0)
        {
            return;
        }

        foreach (var email in pendingEmails)
        {
            await DeliverOrScheduleRetry(email, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task DeliverOrScheduleRetry(EmailOutboxMessage email, CancellationToken cancellationToken)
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
            email.LastError = exception.Message[..Math.Min(exception.Message.Length, MaxStoredErrorLength)];
            logger.LogWarning(
                exception,
                "Email outbox message {EmailId} could not be delivered; attempt {AttemptCount}",
                email.Id,
                email.AttemptCount);
        }
    }
}
