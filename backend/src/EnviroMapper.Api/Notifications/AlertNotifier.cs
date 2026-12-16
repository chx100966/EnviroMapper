using System.Net;
using System.Net.Mail;
using System.Text;
using System.Threading.Channels;
using EnviroMapper.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Notifications;

/// <summary>Notifications:* settings. E-mail is off while Smtp:Host or Smtp:From is not set.</summary>
public sealed class NotificationOptions
{
    /// <summary>Address of the web app, for the link in the e-mail (e.g. https://d123.cloudfront.net).</summary>
    public string? AppUrl { get; set; }

    public SmtpOptions Smtp { get; set; } = new();
}

/// <summary>Any SMTP server with STARTTLS; for Resend: smtp.resend.com, port 587, user "resend", the API key as password.</summary>
public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? From { get; set; }
    public bool EnableSsl { get; set; } = true;
}

/// <summary>
/// E-mails every user who has notifications on (User.NotifyByEmail) when an alert opens. Sending
/// happens in the background, so a slow mail server never holds up the processing of readings.
/// </summary>
public sealed class AlertNotifier(NotificationOptions options, IServiceScopeFactory scopes, ILogger<AlertNotifier> logger) : BackgroundService
{
    // shortcut: in-memory queue, alerts not yet mailed are lost on restart; upgrade to an outbox table if delivery must be guaranteed.
    private readonly Channel<Alert> _queue = Channel.CreateBounded<Alert>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropWrite });

    public bool Enabled => !string.IsNullOrWhiteSpace(options.Smtp.Host) && !string.IsNullOrWhiteSpace(options.Smtp.From);

    public void Enqueue(Alert alert)
    {
        if (Enabled && !_queue.Writer.TryWrite(alert))
        {
            logger.LogWarning("Notification queue full: no e-mail for alert {AlertId}", alert.Id);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            logger.LogInformation("Notifications:Smtp:Host / From are not set: no e-mail notifications");
            return;
        }

        await foreach (var alert in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await SendAsync(alert, stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Could not send the e-mail for alert {AlertId}", alert.Id);
            }
        }
    }

    private async Task SendAsync(Alert alert, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var recipients = await db.Users.Where(u => u.NotifyByEmail).Select(u => u.Email).ToListAsync(cancellationToken);
        if (recipients.Count == 0)
        {
            return;
        }
        var deviceName = await db.Devices.Where(d => d.Id == alert.DeviceId).Select(d => d.Name).FirstOrDefaultAsync(cancellationToken);
        var email = AlertEmail.Compose(alert, deviceName, options.AppUrl);

        using var message = new MailMessage
        {
            From = new MailAddress(options.Smtp.From!),
            Subject = email.Subject,
            Body = email.Body,
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
        };
        // Bcc: recipients do not see each other's addresses.
        foreach (var recipient in recipients)
        {
            message.Bcc.Add(recipient);
        }

        // shortcut: System.Net.Mail (STARTTLS only, no implicit TLS on 465); switch to MailKit if a provider needs more.
        using var smtp = new SmtpClient(options.Smtp.Host, options.Smtp.Port)
        {
            EnableSsl = options.Smtp.EnableSsl,
            Credentials = string.IsNullOrEmpty(options.Smtp.Username) ? null : new NetworkCredential(options.Smtp.Username, options.Smtp.Password),
        };
        await smtp.SendMailAsync(message, cancellationToken);
        logger.LogInformation("Alert {AlertId} e-mailed to {Count} recipients", alert.Id, recipients.Count);
    }
}
