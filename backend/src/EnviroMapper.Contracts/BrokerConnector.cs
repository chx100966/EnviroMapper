using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace EnviroMapper.Contracts;

public static class BrokerConnector
{
    /// <summary>
    /// Opens a connection to the broker (amqp:// URL, BROKER_URL / Broker__Url), retrying until it is
    /// reachable: in ECS the services start in no particular order. Once open, the client recovers
    /// the connection and its queues, bindings and consumers by itself after a broker restart.
    /// </summary>
    public static async Task<IConnection> ConnectAsync(
        string url, string clientName, ILogger logger, CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(url),
            ClientProvidedName = clientName,
            AutomaticRecoveryEnabled = true,
            TopologyRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5),
        };

        var delay = TimeSpan.FromSeconds(2);
        while (true)
        {
            try
            {
                var connection = await factory.CreateConnectionAsync(cancellationToken);
                logger.LogInformation("Connected to the broker at {Host}", factory.HostName);
                return connection;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning("Broker not reachable yet ({Error}); retrying in {Delay}s", e.Message, delay.TotalSeconds);
                await Task.Delay(delay, cancellationToken);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
            }
        }
    }

    /// <summary>Declares the exchange with the validated readings (idempotent, same arguments everywhere).</summary>
    public static Task DeclareValidatedTelemetryExchangeAsync(IChannel channel, CancellationToken cancellationToken) =>
        channel.ExchangeDeclareAsync(
            Messaging.ValidatedTelemetryExchange, ExchangeType.Topic, durable: true, autoDelete: false,
            cancellationToken: cancellationToken);

    /// <summary>Declares the AI result exchanges (raw and validated), idempotent like the one above.</summary>
    public static async Task DeclareAiResultExchangesAsync(IChannel channel, CancellationToken cancellationToken)
    {
        foreach (var exchange in new[] { Messaging.AiResultsExchange, Messaging.ValidatedAiResultsExchange })
        {
            await channel.ExchangeDeclareAsync(
                exchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        }
    }
}
