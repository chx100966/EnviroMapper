using System.Text.Json;
using EnviroMapper.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace EnviroMapper.Ingest;

/// <summary>
/// ingest.telemetry queue -> validation -> TimescaleDB -> telemetry.validated exchange.
/// An invalid message is rejected without requeue, so the broker moves it to the dead-letter queue
/// for inspection. A database failure puts the message back on the queue to try again.
/// </summary>
public sealed class IngestWorker(
    IConfiguration configuration,
    TelemetryMigrator migrator,
    TelemetryValidator validator,
    TelemetryStore store,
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
        await channel.BasicQosAsync(0, 50, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) => HandleAsync(channel, delivery, stoppingToken);
        await channel.BasicConsumeAsync(Messaging.IngestQueue, autoAck: false, consumer, stoppingToken);
        logger.LogInformation("Consuming {Queue}", Messaging.IngestQueue);

        await Task.Delay(Timeout.Infinite, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        var outcome = validator.Validate(delivery.Body.Span, delivery.RoutingKey);
        if (!outcome.IsValid)
        {
            logger.LogWarning("Rejected message on {RoutingKey}: {Error}", delivery.RoutingKey, outcome.Error);
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellationToken);
            return;
        }

        var message = outcome.Message!;
        try
        {
            var inserted = await store.SaveAsync(message, cancellationToken);
            if (inserted > 0)
            {
                var body = JsonSerializer.SerializeToUtf8Bytes(message, Json);
                await channel.BasicPublishAsync(
                    Messaging.ValidatedTelemetryExchange,
                    $"{message.Mode}.{message.DeviceId}",
                    mandatory: false,
                    new BasicProperties { ContentType = "application/json", Persistent = true, MessageId = message.MessageId.ToString() },
                    body,
                    cancellationToken);
            }
            else
            {
                logger.LogDebug("Duplicate message {MessageId} from {DeviceId}", message.MessageId, message.DeviceId);
            }
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not store message {MessageId}; returning it to the queue", message.MessageId);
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
