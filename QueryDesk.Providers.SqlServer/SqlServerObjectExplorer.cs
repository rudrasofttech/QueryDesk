using Microsoft.Data.SqlClient;
using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;

namespace QueryDesk.Providers.SqlServer;

/// <summary>
/// Lazy catalog browsing. Each expand runs one small query against sys.* views on a pooled
/// connection; nothing is cached or prefetched, so a server with thousands of databases or
/// objects costs nothing until the user opens that folder.
/// Each catalog query connects to the database it reads (Initial Catalog) and uses plain sys.*
/// views. Three-part names like [db].sys.objects would be shorter but fail on Azure SQL Database,
/// which does not support cross-database queries. Object names are passed as parameters.
/// </summary>
internal sealed class SqlServerObjectExplorer : IObjectExplorerProvider
{
    private const int CatalogTimeoutSeconds = 30;

    private const string TableTypes = "'U'";
    private const string ViewTypes = "'V'";
    private const string ProcedureTypes = "'P','PC'";
    private const string FunctionTypes = "'FN','IF','TF','FS','FT'";
    private const string TriggerTypes = "'TR'";
    private const string SearchableTypes = "'U','V','P','PC','FN','IF','TF','FS','FT','TR'";

    public async Task<IReadOnlyList<ExplorerNode>> GetChildrenAsync(IServerConnection connection, ExplorerNode? parent, CancellationToken cancellationToken)
    {
        var server = (SqlServerConnection)connection;

        if (parent is null)
        {
            var databases = await ReadDatabasesAsync(server, cancellationToken).ConfigureAwait(false);
            var nodes = databases.Where(d => !d.IsSystem).Select(d => d.Node).ToList();
            nodes.Insert(0, new ExplorerNode(ExplorerNodeKind.Folder, "System Databases")
            {
                Folder = ExplorerFolder.SystemDatabases,
                HasChildren = true,
            });
            return nodes;
        }

        return parent switch
        {
            { Kind: ExplorerNodeKind.Folder, Folder: ExplorerFolder.SystemDatabases } =>
                (await ReadDatabasesAsync(server, cancellationToken).ConfigureAwait(false))
                    .Where(d => d.IsSystem).Select(d => d.Node).ToList(),

            { Kind: ExplorerNodeKind.Database } => DatabaseFolders(parent.Name),

            { Kind: ExplorerNodeKind.Folder, Database: { } db } => parent.Folder switch
            {
                ExplorerFolder.Tables => await ReadObjectsAsync(server, db, TableTypes, cancellationToken).ConfigureAwait(false),
                ExplorerFolder.Views => await ReadObjectsAsync(server, db, ViewTypes, cancellationToken).ConfigureAwait(false),
                ExplorerFolder.StoredProcedures => await ReadObjectsAsync(server, db, ProcedureTypes, cancellationToken).ConfigureAwait(false),
                ExplorerFolder.Functions => await ReadObjectsAsync(server, db, FunctionTypes, cancellationToken).ConfigureAwait(false),
                ExplorerFolder.Triggers => await ReadObjectsAsync(server, db, TriggerTypes, cancellationToken).ConfigureAwait(false),
                _ => [],
            },

            { Kind: ExplorerNodeKind.Table or ExplorerNodeKind.View, Database: { } db, Schema: { } schema } =>
                await ReadColumnsAsync(server, db, schema, parent.Name, cancellationToken).ConfigureAwait(false),

            _ => [],
        };
    }

    public async Task<IReadOnlyList<string>> GetDatabasesAsync(IServerConnection connection, CancellationToken cancellationToken)
    {
        var databases = await ReadDatabasesAsync((SqlServerConnection)connection, cancellationToken).ConfigureAwait(false);
        return databases.Where(d => d.Node.HasChildren).Select(d => d.Node.Name).ToList();
    }

    public Task<IReadOnlyList<ExplorerNode>> GetSearchableObjectsAsync(IServerConnection connection, string database, CancellationToken cancellationToken) =>
        ReadObjectsAsync((SqlServerConnection)connection, database, SearchableTypes, cancellationToken);

    public string? BuildDefaultScript(ExplorerNode node)
    {
        if (node.Schema is null)
        {
            return null;
        }

        var name = $"{Quote(node.Schema)}.{Quote(node.Name)}";
        return node.Kind switch
        {
            ExplorerNodeKind.Table or ExplorerNodeKind.View => $"SELECT TOP (1000) *\r\nFROM {name};\r\n",
            ExplorerNodeKind.StoredProcedure => $"EXEC {name};\r\n",
            ExplorerNodeKind.Function when node.Tag is "FN" or "FS" => $"SELECT {name}();\r\n",
            ExplorerNodeKind.Function => $"SELECT *\r\nFROM {name}();\r\n",
            _ => null,
        };
    }

    public async Task<string> ScriptObjectAsync(IServerConnection connection, ExplorerNode node, ScriptAction action, CancellationToken cancellationToken)
    {
        if (!node.IsProgrammable || node.Schema is null || node.Database is null)
        {
            throw new ArgumentException($"{node.Kind} objects can't be scripted.", nameof(node));
        }

        if (action == ScriptAction.Drop)
        {
            return SqlModuleScripter.ScriptDrop(node);
        }

        const string sql = """
            SELECT m.definition, m.uses_ansi_nulls, m.uses_quoted_identifier
            FROM sys.sql_modules AS m
            WHERE m.object_id = OBJECT_ID(@name);
            """;

        var server = (SqlServerConnection)connection;
        await using var sqlConnection = await server.OpenPooledAsync(node.Database, cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, sqlConnection) { CommandTimeout = CatalogTimeoutSeconds };
        command.Parameters.Add(new SqlParameter("@name", System.Data.SqlDbType.NVarChar, 600)
        {
            Value = $"{Quote(node.Schema)}.{Quote(node.Name)}",
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return $"-- {node.QualifiedName} was not found in [{node.Database}]. It may have been dropped or renamed; refresh the explorer.\r\n";
        }

        if (reader.IsDBNull(0))
        {
            // NULL definition = WITH ENCRYPTION, or no VIEW DEFINITION permission.
            return $"-- The definition of {node.QualifiedName} is not available.\r\n" +
                   "-- It was created WITH ENCRYPTION, or your login lacks VIEW DEFINITION permission.\r\n";
        }

        return SqlModuleScripter.Script(reader.GetString(0), action, reader.GetBoolean(1), reader.GetBoolean(2));
    }

    internal static string Quote(string identifier) => "[" + identifier.Replace("]", "]]") + "]";

    private static List<ExplorerNode> DatabaseFolders(string database) =>
    [
        Folder("Tables", ExplorerFolder.Tables, database),
        Folder("Views", ExplorerFolder.Views, database),
        Folder("Stored Procedures", ExplorerFolder.StoredProcedures, database),
        Folder("Functions", ExplorerFolder.Functions, database),
        Folder("Triggers", ExplorerFolder.Triggers, database),
    ];

    private static ExplorerNode Folder(string name, ExplorerFolder folder, string database) =>
        new(ExplorerNodeKind.Folder, name) { Folder = folder, Database = database, HasChildren = true };

    private readonly record struct DatabaseRow(ExplorerNode Node, bool IsSystem);

    private static async Task<List<DatabaseRow>> ReadDatabasesAsync(SqlServerConnection server, CancellationToken cancellationToken)
    {
        // No HAS_DBACCESS filter: on Azure SQL it reports 0 for every database except the current one,
        // which hid user databases. List what the server lists (as SSMS does); expanding a database the
        // login can't open shows the error on that node.
        const string sql = """
            SELECT name, database_id, state_desc
            FROM sys.databases
            ORDER BY name;
            """;

        var result = new List<DatabaseRow>();
        await using var connection = await OpenForDatabaseListAsync(server, cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = CatalogTimeoutSeconds };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = reader.GetString(0);
            var id = reader.GetInt32(1);
            var state = reader.GetString(2);
            bool online = string.Equals(state, "ONLINE", StringComparison.OrdinalIgnoreCase);

            var node = new ExplorerNode(ExplorerNodeKind.Database, name)
            {
                Database = name,
                HasChildren = online,
                Detail = online ? null : state.ToLowerInvariant(),
            };
            result.Add(new DatabaseRow(node, IsSystem: id <= 4));
        }

        return result;
    }

    /// <summary>
    /// On Azure SQL, sys.databases lists every database only when queried from master; from a user
    /// database it lists just master and itself. Try master first and fall back to the profile's
    /// default database for logins that can't open master (e.g. contained database users).
    /// </summary>
    private static async Task<SqlConnection> OpenForDatabaseListAsync(SqlServerConnection server, CancellationToken cancellationToken)
    {
        try
        {
            return await server.OpenPooledAsync("master", cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException)
        {
            return await server.OpenPooledAsync(null, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<IReadOnlyList<ExplorerNode>> ReadObjectsAsync(
        SqlServerConnection server, string database, string typeList, CancellationToken cancellationToken)
    {
        var sql = $"""
            SELECT s.name, o.name, RTRIM(o.type), p.name
            FROM sys.objects AS o
            JOIN sys.schemas AS s ON s.schema_id = o.schema_id
            LEFT JOIN sys.objects AS p ON p.object_id = o.parent_object_id
            WHERE o.type IN ({typeList}) AND o.is_ms_shipped = 0
            ORDER BY s.name, o.name;
            """;

        var result = new List<ExplorerNode>();
        await using var connection = await server.OpenPooledAsync(database, cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = CatalogTimeoutSeconds };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var type = reader.GetString(2);
            var kind = type switch
            {
                "U" => ExplorerNodeKind.Table,
                "V" => ExplorerNodeKind.View,
                "P" or "PC" => ExplorerNodeKind.StoredProcedure,
                "TR" => ExplorerNodeKind.Trigger,
                _ => ExplorerNodeKind.Function,
            };

            result.Add(new ExplorerNode(kind, reader.GetString(1))
            {
                Database = database,
                Schema = reader.GetString(0),
                HasChildren = kind is ExplorerNodeKind.Table or ExplorerNodeKind.View,
                Tag = type,
                Detail = kind switch
                {
                    ExplorerNodeKind.Function => type is "FN" or "FS" ? "scalar" : "table-valued",
                    ExplorerNodeKind.Trigger when !reader.IsDBNull(3) => $"on {reader.GetString(3)}",
                    _ => null,
                },
            });
        }

        return result;
    }

    private static async Task<IReadOnlyList<ExplorerNode>> ReadColumnsAsync(
        SqlServerConnection server, string database, string schema, string objectName, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT c.name, t.name, c.max_length, c.precision, c.scale, c.is_nullable, c.is_identity,
                   CAST(CASE WHEN EXISTS (
                       SELECT 1 FROM sys.index_columns AS ic
                       JOIN sys.indexes AS i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                       WHERE i.is_primary_key = 1 AND ic.object_id = c.object_id AND ic.column_id = c.column_id)
                   THEN 1 ELSE 0 END AS bit)
            FROM sys.columns AS c
            JOIN sys.types AS t ON t.user_type_id = c.user_type_id
            WHERE c.object_id = OBJECT_ID(@name)
            ORDER BY c.column_id;
            """;

        var result = new List<ExplorerNode>();
        await using var connection = await server.OpenPooledAsync(database, cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = CatalogTimeoutSeconds };
        command.Parameters.Add(new SqlParameter("@name", System.Data.SqlDbType.NVarChar, 600)
        {
            Value = $"{Quote(schema)}.{Quote(objectName)}",
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var type = FormatType(reader.GetString(1), reader.GetInt16(2), reader.GetByte(3), reader.GetByte(4));
            var details = new List<string>(4);
            if (reader.GetBoolean(7)) details.Add("PK");
            details.Add(type);
            if (reader.GetBoolean(6)) details.Add("identity");
            details.Add(reader.GetBoolean(5) ? "null" : "not null");

            result.Add(new ExplorerNode(ExplorerNodeKind.Column, reader.GetString(0))
            {
                Database = database,
                Parent = $"{schema}.{objectName}",
                Detail = string.Join(", ", details),
                Tag = reader.GetBoolean(7) ? "PK" : null,
            });
        }

        return result;
    }

    internal static string FormatType(string type, short maxLength, byte precision, byte scale) => type switch
    {
        "varchar" or "char" or "varbinary" or "binary" =>
            $"{type}({(maxLength == -1 ? "max" : maxLength.ToString())})",
        "nvarchar" or "nchar" =>
            $"{type}({(maxLength == -1 ? "max" : (maxLength / 2).ToString())})",
        "decimal" or "numeric" => $"{type}({precision},{scale})",
        "datetime2" or "time" or "datetimeoffset" => $"{type}({scale})",
        _ => type,
    };
}
