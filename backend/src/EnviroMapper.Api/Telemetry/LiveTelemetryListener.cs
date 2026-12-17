using System.Text.Json;
using EnviroMapper.Api.Alerts;
using EnviroMapper.Api.Endpoints;
using EnviroMapper.Api.Notifications;
using EnviroMapper.Contracts;
using Microsoft.AspNetCore.SignalR;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace EnviroMapper.Api.Telemetry;

/// <summary>
/// Subscribes to what the ingest service publishes after validating and storing it: readings
/// (telemetry.validated), checked against the alarm thresholds and pushed to the web app, and AI
/// results (ai.validated), turned into AI alerts. Alerts that open are e-mailed (AlertNotifier).
/// Uses its own exclusive, auto-deleted queues: what arrives while the API is down is in the
/// database anyway, only the live push and alert checks for that time are skipped.
/// </summary>
public sealed class LiveTelemetryListener(
    IConfiguration configuration,
    IServiceScopeFactory scopes,
    IHubContext<TelemetryHub> hub,
    AlertNotifier notifier,
    AiResultPublisher publisher,
    ILogger<LiveTelemetryListener> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var url = configuration["Broker:Url"];
        if (string.IsNullOrWhiteSpace(url))
        {
            logger.LogWarning("Broker:Url is not set: no live readings and no alerts");
            return;
        }

        await using var connection = await BrokerConnector.ConnectAsync(url, "api", logger, stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await BrokerConnector.DeclareValidatedTelemetryExchangeAsync(channel, stoppingToken);
        await BrokerConnector.DeclareAiResultExchangesAsync(channel, stoppingToken);
        await channel.BasicQosAsync(0, 20, false, stoppingToken);
        // A channel of its own for publishing (the LLM's escalation decisions), apart from consuming.
        await using var publishing = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        publisher.Attach(publishing);

        await ListenAsync<ValidatedTelemetry>(channel, Messaging.ValidatedTelemetryExchange, async (message, scope, ct) =>
        {
            await hub.Clients.All.SendAsync("reading", message, ct);
            return await scope.ServiceProvider.GetRequiredService<ThresholdEvaluator>().EvaluateAsync(message, ct);
        }, stoppingToken);
        await ListenAsync<ValidatedAiResult>(channel, Messaging.ValidatedAiResultsExchange, (result, scope, ct) =>
            scope.ServiceProvider.GetRequiredService<AnomalyEvaluator>().EvaluateAsync(result, ct), stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    private async Task ListenAsync<T>(
        IChannel channel,
        string exchange,
        Func<T, AsyncServiceScope, CancellationToken, Task<IReadOnlyList<ThresholdEvaluator.Change>>> evaluate,
        CancellationToken stoppingToken)
    {
        var queue = await channel.QueueDeclareAsync(
            "", durable: false, exclusive: true, autoDelete: true, cancellationToken: stoppingToken);
        await channel.QueueBindAsync(queue.QueueName, exchange, "#", cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<T>(delivery.Body.Span, Json);
                if (message is not null)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    foreach (var change in await evaluate(message, scope, stoppingToken))
                    {
                        if (change.Opened)
                        {
                            logger.LogInformation("Alert opened: {Device} {Message}", change.Alert.DeviceId, change.Alert.Message);
                            notifier.Enqueue(change.Alert);
                        }
                        await hub.Clients.All.SendAsync("alert", AlertDto.From(change.Alert), stoppingToken);
                    }
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Could not process a message from {Exchange}", exchange);
            }
            // Acknowledged either way: the message is already stored, and retrying it would only
            // repeat the failure.
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
        };
        await channel.BasicConsumeAsync(queue.QueueName, autoAck: false, consumer, stoppingToken);
        logger.LogInformation("Listening to {Exchange}", exchange);
    }
}
