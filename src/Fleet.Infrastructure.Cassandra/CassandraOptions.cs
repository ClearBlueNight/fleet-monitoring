namespace Fleet.Infrastructure.Cassandra;

public sealed class CassandraOptions
{
    public const string SectionName = "Cassandra";

    public string ContactPort { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 9042;
    public string Keyspace { get; set; } = "fleet";

    // When api on host whice cassandra is in docker
    public bool UseLocalhostTranslator { get; set; } = false;
}