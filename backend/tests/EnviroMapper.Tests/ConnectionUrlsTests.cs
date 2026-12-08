using EnviroMapper.Contracts;

namespace EnviroMapper.Tests;

public class ConnectionUrlsTests
{
    [Fact]
    public void Converts_a_postgresql_url()
    {
        Assert.Equal(
            "Host=127.0.0.1;Port=5432;Database=enviromapper_telemetry;Username=enviromapper_telemetry;Password=s3cret",
            ConnectionUrls.ToNpgsqlConnectionString("postgresql://enviromapper_telemetry:s3cret@127.0.0.1:5432/enviromapper_telemetry"));
    }

    [Fact]
    public void Decodes_and_quotes_special_characters()
    {
        Assert.Equal(
            "Host=db;Port=5432;Database=t;Username=u;Password='a;b'",
            ConnectionUrls.ToNpgsqlConnectionString("postgres://u:a%3Bb@db/t"));
    }

    [Fact]
    public void Leaves_a_connection_string_alone()
    {
        const string value = "Host=localhost;Database=x";
        Assert.Equal(value, ConnectionUrls.ToNpgsqlConnectionString(value));
    }
}
