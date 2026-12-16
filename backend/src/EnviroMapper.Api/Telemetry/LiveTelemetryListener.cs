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
/// Subscribes to the validated readings the ingest service publishes (telemetry.validated), checks
/// them against the alarm thresholds and pushes readings and alert changes to the web app.
/// Uses its own exclusive, auto-deleted queue: readings that arrive while the API is down are in the
/// database anyway, only the live push and threshold checks for that time are skipped.
/// </summary>
public sealed class LiveTelemetryListener(
    IConfiguration configuration,
    IServiceScopeFactory scopes,
    IHubContext<TelemetryHub> hub,
    AlertNotifier notifier,
    ILogger<LiveTelemetryListener> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var url = configuration["Broker:Url"];
        if (string.IsNullOrWhiteSpace(url))
        {
            logger.LogWarning("Broker:Url is not set: no live readings and no threshold alerts");
            return;
        }

        await using var connection = await BrokerConnector.ConnectAsync(url, "api", logger, stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await BrokerConnector.DeclareValidatedTelemetryExchangeAsync(channel, stoppingToken);
        var queue = await channel.QueueDeclareAsync(
            "", durable: false, exclusive: true, autoDelete: true, cancellationToken: stoppingToken);
        await channel.QueueBindAsync(queue.QueueName, Messaging.ValidatedTelemetryExchange, "#", cancellationToken: stoppingToken);
        await channel.BasicQosAsync(0, 20, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) => HandleAsync(channel, delivery, stoppingToken);
        await channel.BasicConsumeAsync(queue.QueueName, autoAck: false, consumer, stoppingToken);
        logger.LogInformation("Listening to {Exchange}", Messaging.ValidatedTelemetryExchange);

        await Task.Delay(Timeout.Infinite, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        try
        {
            var message = JsonSerializer.Deserialize<ValidatedTelemetry>(delivery.Body.Span, Json);
            if (message is not null)
            {
                await hub.Clients.All.SendAsync("reading", message, cancellationToken);

                await using var scope = scopes.CreateAsyncScope();
                var evaluator = scope.ServiceProvider.GetRequiredService<ThresholdEvaluator>();
                foreach (var change in await evaluator.EvaluateAsync(message, cancellationToken))
                {
                    if (change.Opened)
                    {
                        logger.LogInformation("Alert opened: {Device} {Message}", change.Alert.DeviceId, change.Alert.Message);
                        notifier.Enqueue(change.Alert);
                    }
                    await hub.Clients.All.SendAsync("alert", AlertDto.From(change.Alert), cancellationToken);
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not process a validated reading");
        }
        // Acknowledged either way: a reading that fails here is still stored, and retrying it would
        // only repeat the failure.
        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
    }
}
