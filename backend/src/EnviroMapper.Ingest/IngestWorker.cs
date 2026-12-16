using System.Text.Json;
using EnviroMapper.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace EnviroMapper.Ingest;

/// <summary>
/// ingest.telemetry queue -> validation -> TimescaleDB -> telemetry.validated exchange, and the same
/// for the AI results: ingest.ai-results queue -> validation -> ai_results -> ai.validated exchange.
/// An invalid message is rejected without requeue, so the broker moves it to the dead-letter queue
/// for inspection. A database failure puts the message back on the queue to try again.
/// </summary>
public sealed class IngestWorker(
    IConfiguration configuration,
    TelemetryMigrator migrator,
    TelemetryValidator validator,
    TelemetryStore store,
    AiResultValidator aiValidator,
    AiResultStore aiStore,
    ILogger<IngestWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await MigrateWithRetryAsync(stoppingToken);

        var brokerUrl = configuration["BROKER_URL"]
            ?? throw new InvalidOperationException("BROKER_URL is not set");
        await using var connection = await BrokerConnector.ConnectAsync(brokerUrl, "ingest", logger, stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await BrokerConnector.DeclareValidatedTelemetryExchangeAsync(channel, stoppingToken);
        await BrokerConnector.DeclareAiResultExchangesAsync(channel, stoppingToken);
        // Same arguments as in broker/definitions.template.json, so declaring it again is a no-op.
        await channel.QueueDeclareAsync(
            Messaging.AiIngestQueue, durable: true, exclusive: false, autoDelete: false,
            new Dictionary<string, object?> { ["x-queue-type"] = "classic", ["x-dead-letter-exchange"] = Messaging.DeadLetterExchange },
            cancellationToken: stoppingToken);
        await channel.QueueBindAsync(Messaging.AiIngestQueue, Messaging.AiResultsExchange, "#", cancellationToken: stoppingToken);
        await channel.BasicQosAsync(0, 50, false, stoppingToken);

        await ConsumeAsync(channel, Messaging.IngestQueue, delivery => HandleAsync(
            channel, delivery, validator.Validate(delivery.Body.Span, delivery.RoutingKey), store.SaveAsync,
            Messaging.ValidatedTelemetryExchange, m => (m.MessageId, m.Mode, m.DeviceId), stoppingToken), stoppingToken);
        await ConsumeAsync(channel, Messaging.AiIngestQueue, delivery => HandleAsync(
            channel, delivery, aiValidator.Validate(delivery.Body.Span), aiStore.SaveAsync,
            Messaging.ValidatedAiResultsExchange, m => (m.MessageId, m.Mode, m.DeviceId), stoppingToken), stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    private async Task ConsumeAsync(IChannel channel, string queue, Func<BasicDeliverEventArgs, Task> handle, CancellationToken cancellationToken)
    {
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) => handle(delivery);
        await channel.BasicConsumeAsync(queue, autoAck: false, consumer, cancellationToken);
        logger.LogInformation("Consuming {Queue}", queue);
    }

    /// <summary>Stores a validated message and republishes it; <paramref name="describe"/> gives its ID and routing.</summary>
    private async Task HandleAsync<T>(
        IChannel channel,
        BasicDeliverEventArgs delivery,
        ValidationOutcome<T> outcome,
        Func<T, CancellationToken, Task<int>> save,
        string exchange,
        Func<T, (Guid MessageId, string Mode, string DeviceId)> describe,
        CancellationToken cancellationToken) where T : class
    {
        if (!outcome.IsValid)
        {
            logger.LogWarning("Rejected message on {RoutingKey}: {Error}", delivery.RoutingKey, outcome.Error);
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellationToken);
            return;
        }

        var message = outcome.Message!;
        var (messageId, mode, deviceId) = describe(message);
        try
        {
            var inserted = await save(message, cancellationToken);
            if (inserted > 0)
            {
                var body = JsonSerializer.SerializeToUtf8Bytes(message, Json);
                await channel.BasicPublishAsync(
                    exchange,
                    $"{mode}.{deviceId}",
                    mandatory: false,
                    new BasicProperties { ContentType = "application/json", Persistent = true, MessageId = messageId.ToString() },
                    body,
                    cancellationToken);
            }
            else
            {
                logger.LogDebug("Duplicate message {MessageId} from {DeviceId}", messageId, deviceId);
            }
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not store message {MessageId}; returning it to the queue", messageId);
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, cancellationToken);
        }
    }

    private async Task MigrateWithRetryAsync(CancellationToken cancellationToken)
    {
        var delay = TimeSpan.FromSeconds(2);
        while (true)
        {
            try
            {
                await migrator.MigrateAsync(cancellationToken);
                return;
            }
            catch (Exception e) when (e is Npgsql.NpgsqlException or System.Net.Sockets.SocketException)
            {
                logger.LogWarning("Telemetry database not reachable yet ({Error}); retrying in {Delay}s", e.Message, delay.TotalSeconds);
                await Task.Delay(delay, cancellationToken);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
            }
        }
    }
}
