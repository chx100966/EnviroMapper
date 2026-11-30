using MQTTnet;
using System;
using System.Threading.Tasks;

namespace Symulator.Serives
{
    public class MqttService
    {
        private const string MqttHost = "adres";

        private const int MqttPort = 1883;
        private const string MqttTopic =
    "enviromapper/telemetry/industry/sim-industry-01";

        private readonly IMqttClient mqttClient;
        public bool IsConnected => mqttClient.IsConnected;

        public MqttService()
        {
            var factory = new MqttClientFactory();
            mqttClient = factory.CreateMqttClient();
            
        }
        public async Task<bool> ConnectAsync()
        {
            try
            {
                var options = new MqttClientOptionsBuilder()
                    .WithTcpServer(MqttHost, MqttPort)
                    .WithClientId("simulator-industry-01")
                    .WithCleanSession()
                    .Build();

                await mqttClient.ConnectAsync(options);

                return mqttClient.IsConnected;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[MQTT] Błąd połączenia: {ex.Message}"
                );

                return false;
            }
        }
        public async Task PublishAsync(string topic, string json)
        {
            if (!mqttClient.IsConnected)
            {
                System.Diagnostics.Debug.WriteLine(
                    "[MQTT] Brak połączenia z brokerem!"
                );
                return;
            }

            var message = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(json)
                .WithQualityOfServiceLevel(
                    MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce
                )
                .WithRetainFlag(false)
                .Build();

            await mqttClient.PublishAsync(message);

            System.Diagnostics.Debug.WriteLine(
                $"[MQTT] Wysłano wiadomość na temat: {topic}"
            );
        }
        public async Task DisconnectAsync()
        {
            if (mqttClient.IsConnected)
            {
                await mqttClient.DisconnectAsync();

                System.Diagnostics.Debug.WriteLine(
                    "[MQTT] Rozłączono z brokerem."
                );
            }
        }
        public Task PublishTelemetryAsync(string json)
        {
            return PublishAsync(MqttTopic, json);
        }

    }
}