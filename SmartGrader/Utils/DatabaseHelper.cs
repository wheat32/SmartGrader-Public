using Dapper;
using MySql.Data.MySqlClient;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Text;

namespace SmartGrader.Utils
{
    public enum QueryResultType
    {
        Scalar,
        List,
        NoResults,
        Error
    }

    public class QueryResult
    {
        public int QueryNum { get; set; }
        public QueryResultType ResultType { get; set; }
        public Object? Result { get; set; }

        public QueryResult(QueryResultType resultType, Object? result)
        {
            ResultType = resultType;
            Result = result;
        }

        public QueryResult(int queryNum, QueryResultType resultType, Object? result)
        {
            QueryNum = queryNum;
            ResultType = resultType;
            Result = result;
        }
    }

    public class DatabaseHelper
    {
        public String ConnectionString { get; init; } = String.Empty;
        private String sqlUsername = String.Empty;
        private String sqlPassword = String.Empty;
        private bool ConnectionValid { get; set; } = false;
        private List<String> tempDBsUsed = [];

        public DatabaseHelper(String hostname, int port, String username, String password)
        {
            ConnectionString = $"Server={hostname};Port={port};Uid={username};Pwd={password};";
            sqlUsername = username;
            sqlPassword = password;
        }

        public bool TestConnection(out String? error)
        {
            try
            {
                using (MySqlConnection connection = new MySqlConnection(ConnectionString))
                {
                    connection.Open();
                }

                error = null;
                ConnectionValid = true;

                return true;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                error = e.Message;
                ConnectionValid = false;

                return false;
            }
        }

        public async Task<QueryResult> ExecuteQuery(String database, String query)
        {
            if (ConnectionValid == false) throw new InvalidOperationException("Connection is not valid.");

            List<String> beginningKeywords = query.TrimStart()
                .Replace(Environment.NewLine, " ")
                .Replace("\n", " ")
                .Replace("  ", " ")
                .Split(" ")
                .Take(4)
                .ToList();

            String queryType = String.Empty;

            if (beginningKeywords[0].Equals("CREATE")
                || beginningKeywords[0].Equals("ALTER"))
            {
                queryType = beginningKeywords[0] + ' ' + beginningKeywords[1];
            }
            else
            {
                queryType = beginningKeywords[0];
            }

            if (queryType.Equals("CREATE SCHEMA") == false
                && queryType.Equals("CREATE DATABASE") == false
                && await CheckDatabaseExists($"temp_{database}") == false
                && await CheckDatabaseExists(database) == false)
            {
                throw new InvalidOperationException($"Database {database} does not exist.");
            }

            try
            {
                if (String.IsNullOrWhiteSpace(database) == false)
                {
                    if (tempDBsUsed.Contains(database, StringComparer.OrdinalIgnoreCase) == false)
                    {
                        await CreateTempDB(database);
                        tempDBsUsed.Add(database);
                    }
                }
                else if (String.IsNullOrWhiteSpace(database) 
                    && queryType.Equals("CREATE SCHEMA") == false
                    && queryType.Equals("CREATE DATABASE") == false)
                {
                    throw new InvalidOperationException("Database name must be provided for this query.");
                }

                database = $"temp_{database}";

                String newConnectionString = ConnectionString + $"Database={database};";

                switch (queryType)
                {
                    case "SELECT":
                        List<dynamic> selectResults = await DapperSelectQuery(query, newConnectionString);

                        // Return the result
                        if (selectResults.Count == 0)
                        {
                            return new QueryResult(QueryResultType.NoResults, null);
                        }
                        else
                        {
                            return new QueryResult(QueryResultType.List, selectResults);
                        }
                    case "CREATE SCHEMA":
                    case "CREATE DATABASE":
                        // Get the database name
                        String databaseName = query.Split(" ")[^1];

                        bool badSemicolon = databaseName.Equals(";");
                        // If it ends in a semi-colon, remove it
                        if (badSemicolon)
                        {
                            databaseName = query.Split(" ")[^2];
                        }
                        else if (databaseName.EndsWith(';'))
                        {
                            databaseName = databaseName[..^1];
                        }
                        // Add the database to the list of temporary databases
                        tempDBsUsed.Add(databaseName);

                        // Prefix the database name with "temp_"
                        databaseName = $"temp_{databaseName}";

                        // Replace the table name in the query with the new database name
                        if (badSemicolon)
                        {
                            query = query.Replace(query.Split(" ")[^2], databaseName);
                        }
                        else
                        {
                            query = query.Replace(query.Split(" ")[^1], databaseName + ";");
                        }

                        // If the database already exists, drop it
                        await PerformSQLTask($"DROP DATABASE IF EXISTS {databaseName}", ConnectionString);

                        // Run the query
                        await PerformSQLTask(query, ConnectionString);

                        return new QueryResult(QueryResultType.NoResults, null);
                    case "CREATE TABLE":
                    case "CREATE VIEW":
                    case "ALTER TABLE":
                    case "INSERT":
                    case "UPDATE":
                    case "DELETE":
                        // Get the table name
                        int indexToTable = -1;
                        bool insertDummyRow = false;
                        if (queryType.Equals("CREATE TABLE"))
                        {
                            indexToTable = query.IndexOf("TABLE", StringComparison.OrdinalIgnoreCase);
                            indexToTable += indexToTable != -1 ? 5 : 0;

                            insertDummyRow = true;
                        }
                        else if (queryType.Equals("CREATE VIEW"))
                        {
                            indexToTable = query.IndexOf("VIEW", StringComparison.OrdinalIgnoreCase);
                            indexToTable += indexToTable != -1 ? 4 : 0;
                        }
                        else if (queryType.Equals("ALTER TABLE"))
                        {
                            indexToTable = query.IndexOf("TABLE", StringComparison.OrdinalIgnoreCase);
                            indexToTable += indexToTable != -1 ? 5 : 0;
                        }
                        else if (queryType.Equals("INSERT"))
                        {
                            indexToTable = query.IndexOf("INTO", StringComparison.OrdinalIgnoreCase);
                            indexToTable += indexToTable != -1 ? 4 : 0;
                        }
                        else if (queryType.Equals("UPDATE"))
                        {
                            indexToTable = query.IndexOf("UPDATE", StringComparison.OrdinalIgnoreCase);
                            indexToTable += indexToTable != -1 ? 6 : 0;
                        }
                        else if (queryType.Equals("DELETE"))
                        {
                            indexToTable = query.IndexOf("FROM", StringComparison.OrdinalIgnoreCase);
                            indexToTable += indexToTable != -1 ? 4 : 0;
                        }

                        if (indexToTable == -1) throw new InvalidOperationException("Could not find table name in query.");

                        String table = query[indexToTable..].Trim()
                            .Split(" ")[0]
                            .Split(Environment.NewLine)[0]
                            .Split('\n')[0]
                            .Split("(")[0];

                        // Run the query
                        await PerformSQLTask(query, newConnectionString);

                        // Perform a SELECT * on the table
                        List<dynamic> result = await DapperSelectQuery($"SELECT * FROM {table};", newConnectionString);

                        if (insertDummyRow && result.Count == 0)
                        {
                            await InsertDummyRow(newConnectionString, table);
                            // Perform a SELECT * on the table
                            result = await DapperSelectQuery($"SELECT * FROM {table};", newConnectionString);
                        }
                        else
                        {
                            insertDummyRow = false;
                        }

                        // Remove the dummy row
                        if (insertDummyRow)
                        {
                            result.Insert(0, "dummy");
                            await PerformSQLTask($"DELETE FROM {table};", newConnectionString);
                        }

                        // Return the result
                        if(result.Count == 0)
                        {
                            return new QueryResult(QueryResultType.NoResults, null);
                        }
                        else
                        {
                            return new QueryResult(QueryResultType.List, result);
                        }
                    default:
                        return new QueryResult(QueryResultType.Scalar, await PerformSQLMiscTask(query, newConnectionString));
                }
            }
            catch (MySqlException e)
            {
                Console.Error.WriteLine(e.Message);
                return new QueryResult(QueryResultType.Error, e.Message);
            }
        }

        private async Task<bool> CheckDatabaseExists(String databaseName)
        {
            using (var connection = new MySqlConnection(ConnectionString))
            {
                await connection.OpenAsync();
                using (MySqlCommand command = new MySqlCommand($"SHOW DATABASES LIKE '{databaseName}'", connection))
                {
                    using (DbDataReader reader = await command.ExecuteReaderAsync())
                    {
                        return reader.HasRows;
                    }
                }
            }
        }

        private async Task CreateTempDB(String database)
        {
            // Ensure the dump file doesn't already exist
            SSHHelper.ExecuteRemoteCommand($"rm {database}.sql");

            // Dump the original database
            SSHHelper.ExecuteRemoteCommand($"mysqldump -u {sqlUsername} -p{sqlPassword} {database} > {database}.sql");

            // If the temp table already exists, drop it
            await PerformSQLTask($"DROP DATABASE IF EXISTS temp_{database}", ConnectionString);

            // Create the new database
            await PerformSQLTask($"CREATE DATABASE temp_{database}", ConnectionString);

            // Import the dump file into the new database
            SSHHelper.ExecuteRemoteCommand($"mysql -u {sqlUsername} -p{sqlPassword} temp_{database} < {database}.sql");

            // Remove the SQL dump file from the remote server
            SSHHelper.ExecuteRemoteCommand($"rm {database}.sql");
        }

        private async Task<Object?> PerformSQLMiscTask(String query, String connectionString)
        {
            using (MySqlConnection connection = new MySqlConnection(connectionString))
            {
                await connection.OpenAsync();

                MySqlCommand command = new MySqlCommand(query, connection);
                Object? result = await command.ExecuteScalarAsync();

                return result;
            }
        }

        private async Task<int> PerformSQLTask(String query, String connectionString)
        {
            using (MySqlConnection connection = new MySqlConnection(connectionString))
            {
                await connection.OpenAsync();

                MySqlCommand command = new MySqlCommand(query, connection);
                int rowsAffected = await command.ExecuteNonQueryAsync();

                return rowsAffected;
            }
        }

        private async Task<List<dynamic>> DapperSelectQuery(String query, String connectionString)
        {
            using (MySqlConnection connection = new MySqlConnection(connectionString))
            {
                IEnumerable<dynamic>? rows = await connection.QueryAsync(query);
                return rows.ToList();
            }
        }

        private async Task InsertDummyRow(String connectionString, String table)
        {
            using (MySqlConnection connection = new MySqlConnection(connectionString))
            {
                await connection.OpenAsync();

                MySqlCommand describeCommand = new MySqlCommand($"DESCRIBE {table};", connection);
                DataTable schemaTable = new DataTable();

                using (MySqlDataReader reader = describeCommand.ExecuteReader())
                {
                    // Process the result
                    schemaTable.Load(reader);
                }

                // Step 2: Get foreign key information
                String fkQuery = $@"
                SELECT
                    COLUMN_NAME,
                    REFERENCED_TABLE_NAME,
                    REFERENCED_COLUMN_NAME
                FROM
                    INFORMATION_SCHEMA.KEY_COLUMN_USAGE
                WHERE
                    TABLE_SCHEMA = DATABASE()
                    AND TABLE_NAME = '{table}'
                    AND REFERENCED_TABLE_NAME IS NOT NULL";

                MySqlCommand fkCommand = new MySqlCommand(fkQuery, connection);
                DataTable fkTable = new DataTable();

                using (MySqlDataReader fkReader = fkCommand.ExecuteReader())
                {
                    fkTable.Load(fkReader);
                }

                // Construct the INSERT statement with dummy values
                StringBuilder columns = new StringBuilder();
                StringBuilder values = new StringBuilder();

                foreach (DataRow row in schemaTable.Rows)
                {
                    String columnName = row["Field"].ToString()!;
                    String dataType = row["Type"].ToString()!.ToLower();

                    columns.Append($"{columnName}, ");

                    // Generate dummy values based on data type

                    DataRow[] fkRow = fkTable.Select($"COLUMN_NAME = '{columnName}'");
                    if (fkRow.Length > 0)
                    {
                        // This column is a foreign key, get the first primary key from the referenced table
                        String referencedTable = fkRow[0]["REFERENCED_TABLE_NAME"].ToString()!;
                        String referencedColumn = fkRow[0]["REFERENCED_COLUMN_NAME"].ToString()!;
                        String pkQuery = $"SELECT {referencedColumn} FROM {referencedTable} LIMIT 1;";
                        MySqlCommand pkCommand = new MySqlCommand(pkQuery, connection);
                        Object fkValue = pkCommand.ExecuteScalar();
                        values.Append(fkValue != null ? $"{fkValue}, " : "NULL, ");
                    }
                    else if (dataType.Contains("varchar") || dataType.Contains("text") || dataType.Contains("char"))
                    {
                        if (dataType.Contains('(') && dataType.Contains(')'))
                        {
                            int size = int.Parse(dataType[(dataType.IndexOf('(') + 1)..dataType.IndexOf(')')]);
                            if (size >= "dummy".Length)
                            {
                                values.Append("'dummy', ");
                            }
                            else
                            {
                                // Truncate 'dummy' to the specified size
                                values.Append($"'{new String("dummy".Take(size).ToArray())}', ");
                            }
                        }
                        else
                        {
                            values.Append("'dummy', ");
                        }
                    }
                    else if (dataType.Contains("decimal"))
                    {
                        int precision = int.Parse(dataType[(dataType.IndexOf('(') + 1)..dataType.IndexOf(',')]);
                        int scale = int.Parse(dataType[(dataType.IndexOf(',') + 1)..dataType.IndexOf(')')]);
                        String val = new String('1', precision - scale) + "." + new String('1', scale);
                        values.Append($"{val}, ");
                    }
                    else if (dataType.Contains("int") || dataType.Contains("float") || dataType.Contains("double"))
                    {  
                        values.Append("0, ");
                    }
                    else if (dataType.Contains("date") || dataType.Contains("timestamp"))
                    {
                        values.Append("'2024-01-01', ");
                    }
                    else if(dataType.Contains("year"))
                    {
                        values.Append($"{DateTime.Now.Year}, ");
                    }
                    else if (dataType.Contains("bool"))
                    {
                        values.Append("FALSE, ");
                    }
                    else
                    {
                        values.Append("NULL, ");
                    }
                }

                // Remove trailing commas and spaces
                if (columns.Length > 0) columns.Length -= 2;
                if (values.Length > 0) values.Length -= 2;

                // Construct the final INSERT statement
                String insertQuery = $"INSERT INTO {table} ({columns}) VALUES ({values})";

                // Execute the INSERT statement
                MySqlCommand insertCommand = new MySqlCommand(insertQuery, connection);
                insertCommand.ExecuteNonQuery();
            }
        }

        public async Task Cleanup()
        {
            // Delete all temporary databases
            foreach (String db in tempDBsUsed)
            {
                await PerformSQLTask($"DROP DATABASE IF EXISTS temp_{db}", ConnectionString);
            }

            tempDBsUsed.Clear();
        }
    }
}
