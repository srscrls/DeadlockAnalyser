using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Connections;

public sealed class SqlConnectionFactory : ISqlConnectionFactory
{
    public SqlConnection Connect(string server, string database)
    {
        var settings = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, IntegratedSecurity = true,
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = server == "lpc:localhost",
            ApplicationName = "DeadlockAnalyser", ConnectTimeout = 8
        };
        return new SqlConnection(settings.ConnectionString);
    }
}
