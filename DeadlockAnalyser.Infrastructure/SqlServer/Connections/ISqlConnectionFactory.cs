using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Connections;

public interface ISqlConnectionFactory
{
    SqlConnection Connect(string server, string database);
}
