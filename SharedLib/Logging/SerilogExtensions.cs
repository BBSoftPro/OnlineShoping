using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Data.SqlClient;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.MSSqlServer;
using System.Collections.ObjectModel;
using System.Data;

namespace BasisBank.SharedLib.Logging {
    public static class SerilogExtensions {
        public static void ConfigureSharedSerilog(this WebApplicationBuilder builder, string serviceName) {
            if (builder.Environment.IsEnvironment("Testing")) {
                Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();
                builder.Host.UseSerilog();
                return;
            }

            // 1. ამოვიღოთ კონექშენ სტრინგი
            var monitoringConn = builder.Configuration.GetConnectionString("MonitoringConnection")
                                 ?? "Server=.;Database=Monitoring_DB;Trusted_Connection=True;TrustServerCertificate=True;";

            // 2. დავაზღვიოთ ბაზის არსებობა (კრაშის თავიდან ასაცილებლად)
            EnsureDatabaseExists(monitoringConn);

            // 3. სერილოგის დამატებითი სვეტების კონფიგურაცია
            var columnOptions = new ColumnOptions();
            columnOptions.Store.Clear();
            columnOptions.AdditionalColumns = new Collection<SqlColumn>
            {
                new SqlColumn { ColumnName = "ApplicationId", DataType = SqlDbType.Int },
                new SqlColumn { ColumnName = "ApplicationName", DataType = SqlDbType.NVarChar, DataLength = 100 },
                new SqlColumn { ColumnName = "ServiceName", DataType = SqlDbType.NVarChar, DataLength = 250 },
                new SqlColumn { ColumnName = "MethodName", DataType = SqlDbType.NVarChar, DataLength = 100 },
                new SqlColumn { ColumnName = "LocalDate", DataType = SqlDbType.Date },
                new SqlColumn { ColumnName = "LocalTime", DataType = SqlDbType.Time },
                new SqlColumn { ColumnName = "IsRequest", DataType = SqlDbType.Bit },
                new SqlColumn { ColumnName = "IsResponse", DataType = SqlDbType.Bit },
                new SqlColumn { ColumnName = "Data", DataType = SqlDbType.NVarChar, DataLength = -1 },
                new SqlColumn { ColumnName = "GroupId", DataType = SqlDbType.UniqueIdentifier }
            };

            // 4. ლოგერის როქსტარული გამართვა
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("ApplicationName", $"BasisBank.{serviceName}.Api")
                .Enrich.WithProperty("ServiceName", serviceName)
                .WriteTo.Logger(lc => lc
                    .Filter.ByIncludingOnly(le => le.Properties.ContainsKey("LogToDb") && le.Properties["LogToDb"].ToString().Trim('"').Equals("True", StringComparison.OrdinalIgnoreCase))
                    .WriteTo.MSSqlServer(
                        connectionString: monitoringConn,
                        sinkOptions: new MSSqlServerSinkOptions { TableName = "ActivityLogs", AutoCreateSqlTable = true },
                        columnOptions: columnOptions))
                .WriteTo.Console()
                .CreateLogger();

            builder.Host.UseSerilog();
        }

        private static void EnsureDatabaseExists(string connectionString) {
            try {
                var builder = new SqlConnectionStringBuilder(connectionString);
                string targetDatabase = builder.InitialCatalog;

                // დროებით ვუკავშირდებით 'master' ბაზას, რათა შევამოწმოთ/შევქმნათ ჩვენი ბაზა
                builder.InitialCatalog = "master";
                string masterConnectionString = builder.ConnectionString;

                using var connection = new SqlConnection(masterConnectionString);
                connection.Open();

                // ვამოწმებთ, არსებობს თუ არა ბაზა
                string checkQuery = $"SELECT database_id FROM sys.databases WHERE name = '{targetDatabase}'";
                using var checkCommand = new SqlCommand(checkQuery, connection);
                var result = checkCommand.ExecuteScalar();

                if (result == null) {
                    // თუ ბაზა არ არსებობს, ავტომატურად ვქმნით!
                    string createQuery = $"CREATE DATABASE [{targetDatabase}]";
                    using var createCommand = new SqlCommand(createQuery, connection);
                    createCommand.ExecuteScalar();
                }
            }
            catch (Exception ex) {
                // თუ SQL სერვერი საერთოდ გათიშულია, კონსოლში მაინც დავწეროთ, რომ დეველოპერმა იცოდეს
                Console.ForegroundColor = ConsoleColor.Red;
                Console.Error.WriteLine($"[Monitoring DB Error] ვერ მოხერხდა ბაზის ავტომატური შემოწმება/შექმნა: {ex.Message}");
                Console.ResetColor();
            }
        }
    }
}
