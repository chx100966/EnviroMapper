using System.Text.Json.Nodes;
using EnviroMapper.Contracts;
using RabbitMQ.Client;

namespace EnviroMapper.Api.Alerts;

/// <summary>
/// Publishes AI results of the API itself (the LLM's escalation decisions) to ai.results, where
/// ingest validates and stores them like the AI service's. The channel comes from the broker
/// listener once it is connected; until then nothing is published (and that is logged).
/// </summary>
public sealed class AiResultPublisher(ILogger<AiResultPublisher> logger)
{
    private IChannel? channel;

    public void Attach(IChannel connected) => channel = connected;

    public async Task PublishAsync(string routingKey, JsonObject message, CancellationToken ct)
    {
        if (channel is null)
        {
            logger.LogWarning("Not connected to the broker: AI result for {Key} not stored", routingKey);
            return;
        }
        await channel.BasicPublishAsync(Messaging.AiResultsExchange, routingKey, mandatory: false,
            new BasicProperties { ContentType = "application/json", Persistent = true }, System.Text.Encoding.UTF8.GetBytes(message.ToJsonString()), ct);
    }
}
