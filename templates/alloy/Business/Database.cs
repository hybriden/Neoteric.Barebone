using Microsoft.Data.SqlClient;

namespace Alloy.Mvc._1.Business;

/// <summary>Creates an empty database the first time the site is started. The CMS fills it with Alloy's content.</summary>
public static class Database
{
    public static void CreateIfMissing(string connectionString)
    {
        var settings = new SqlConnectionStringBuilder(connectionString);
        var name = settings.InitialCatalog;
        settings.InitialCatalog = "master";

        using var connection = new SqlConnection(settings.ConnectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "IF DB_ID(@name) IS NULL BEGIN DECLARE @sql nvarchar(300) = 'CREATE DATABASE ' + QUOTENAME(@name); EXEC (@sql) END";
        command.Parameters.AddWithValue("@name", name);
        command.ExecuteNonQuery();
    }
}
