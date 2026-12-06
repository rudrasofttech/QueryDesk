using QueryDesk.Core.Models;

namespace QueryDesk.Providers.SqlServer;

/// <summary>
/// "New …" scripts for the Object Explorer context menu. Design choices:
/// - Every template runs as-is (F5) using example names, instead of SSMS-style &lt;placeholders&gt;
///   that fail until filled in. Comments at the top say what to change.
/// - Code objects use CREATE OR ALTER (SQL Server 2016 SP1+, Azure SQL), so the script can be
///   re-run while iterating. Tables have no CREATE OR ALTER, so they use CREATE TABLE.
/// - Templates offered depend on the node: each folder gets its own kinds; a specific table
///   gets trigger and index templates with its name filled in.
/// </summary>
public static class SqlObjectTemplates
{
    private static readonly HashSet<string> SystemDatabases = new(StringComparer.OrdinalIgnoreCase) { "master", "model", "msdb", "tempdb" };

    /// <param name="node">The clicked node; null for the server root.</param>
    /// <param name="isAzureSqlDatabase">Azure SQL Database needs different CREATE DATABASE options and has no SINGLE_USER mode.</param>
    public static IReadOnlyList<ObjectTemplate> For(ExplorerNode? node, bool isAzureSqlDatabase = false) => node switch
    {
        null => [NewDatabase(isAzureSqlDatabase)],
        { Kind: ExplorerNodeKind.Database } when SystemDatabases.Contains(node.Name) => [NewDatabase(isAzureSqlDatabase)],
        { Kind: ExplorerNodeKind.Database } => [NewDatabase(isAzureSqlDatabase), DeleteDatabase(node.Name, isAzureSqlDatabase)],
        { Kind: ExplorerNodeKind.Folder, Folder: ExplorerFolder.Tables } => [NewTable],
        { Kind: ExplorerNodeKind.Folder, Folder: ExplorerFolder.Views } => [NewView],
        { Kind: ExplorerNodeKind.Folder, Folder: ExplorerFolder.StoredProcedures } => [NewProcedure],
        { Kind: ExplorerNodeKind.Folder, Folder: ExplorerFolder.Functions } => [NewScalarFunction, NewInlineFunction, NewMultiStatementFunction],
        { Kind: ExplorerNodeKind.Folder, Folder: ExplorerFolder.Triggers } =>
            [TriggerOnTable("dbo", "SomeTable", fromFolder: true), NewInsteadOfTrigger],
        { Kind: ExplorerNodeKind.Table, Schema: { } schema } => [TriggerOnTable(schema, node.Name, fromFolder: false), IndexOnTable(schema, node.Name)],
        _ => [],
    };

    // ------------------------------------------------------------------ Database

    internal static ObjectTemplate NewDatabase(bool isAzureSqlDatabase) => isAzureSqlDatabase
        ? new ObjectTemplate("New Database…", """
            -- =============================================================================
            -- New Azure SQL database
            -- IMPORTANT: this creates a new database that is BILLED SEPARATELY on your Azure subscription.
            --   1. Rename [NewDatabase].
            --   2. Choose the service tier (EDITION + SERVICE_OBJECTIVE). Basic is the cheapest; more options below.
            --   3. Press F5 and wait: creating a database can take a minute or two. Then refresh the Explorer.
            -- Notes:
            --   - This must run in [master] (this tab is connected to it) and can't be inside a transaction.
            --   - Without the options, Azure uses its default tier, which can cost far more than Basic.
            --   - Your login needs to be the server admin or a member of the dbmanager role in master.
            -- =============================================================================
            CREATE DATABASE [NewDatabase]
            (
                EDITION = 'Basic',
                SERVICE_OBJECTIVE = 'Basic',
                MAXSIZE = 2 GB
            );
            GO

            -- Other common tiers (replace the options above):
            --   Standard S0:                  EDITION = 'Standard',       SERVICE_OBJECTIVE = 'S0'
            --   General Purpose, serverless:  EDITION = 'GeneralPurpose', SERVICE_OBJECTIVE = 'GP_S_Gen5_1'
            --   General Purpose, provisioned: EDITION = 'GeneralPurpose', SERVICE_OBJECTIVE = 'GP_Gen5_2'
            --
            -- Or copy an existing database (schema and data):
            -- CREATE DATABASE [NewDatabase] AS COPY OF [ExistingDatabase];

            """, Database: "master")
        : new ObjectTemplate("New Database…", """
            -- =============================================================================
            -- New database
            --   1. Rename [NewDatabase].
            --   2. Press F5, then refresh the Explorer.
            --   3. Optional: use the explicit version below instead, to choose file locations,
            --      sizes and collation, and set the recovery model.
            -- Notes:
            --   - This tab is connected to [master].
            --   - Without options, the files go to the server's default data/log folders and copy
            --     their settings from the [model] database.
            -- =============================================================================
            CREATE DATABASE [NewDatabase];
            GO

            -- ---------- Optional: explicit settings (run this INSTEAD of the CREATE DATABASE above) ----------
            -- CREATE DATABASE [NewDatabase]
            -- ON PRIMARY
            --     (NAME = N'NewDatabase',     FILENAME = N'D:\SqlData\NewDatabase.mdf',     SIZE = 256MB, FILEGROWTH = 256MB)
            -- LOG ON
            --     (NAME = N'NewDatabase_log', FILENAME = N'D:\SqlLogs\NewDatabase_log.ldf', SIZE = 128MB, FILEGROWTH = 128MB)
            -- COLLATE Latin1_General_100_CI_AS_SC_UTF8;   -- leave out to use the server's collation
            -- GO

            -- Recovery model: SIMPLE suits development/test (the log doesn't keep growing);
            -- FULL is for production databases that take log backups (point-in-time restore).
            -- ALTER DATABASE [NewDatabase] SET RECOVERY SIMPLE;
            -- GO

            """, Database: "master");

    /// <summary>
    /// A guarded DROP DATABASE script. It is a single batch that does nothing unless the user has typed
    /// the database name into @ConfirmName, so pressing F5 by accident can't delete anything.
    /// </summary>
    internal static ObjectTemplate DeleteDatabase(string database, bool isAzureSqlDatabase)
    {
        var quoted = TableScripter.Quote(database);
        var literal = "N'" + database.Replace("'", "''") + "'";

        var lines = new List<string>
        {
            "-- =============================================================================",
            $"-- DELETE DATABASE {quoted}",
            "-- This PERMANENTLY deletes the database and ALL of its data.",
        };

        if (isAzureSqlDatabase)
        {
            lines.Add("--   1. Be sure you no longer need it. Azure can usually restore a deleted database from the portal");
            lines.Add("--      (SQL server > Deleted databases) within its backup retention period, but don't rely on that.");
        }
        else
        {
            lines.Add("--   1. Make sure you have a recent backup, for example:");
            lines.Add($"--      BACKUP DATABASE {quoted} TO DISK = N'D:\\Backups\\{database.Replace("'", "''")}.bak' WITH COPY_ONLY;");
        }

        lines.AddRange(
        [
            "--   2. Type the database name into @ConfirmName below, exactly as shown.",
            "--   3. Press F5.",
            "-- Safety: nothing happens until the name matches, so an accidental F5 can't delete anything.",
            "-- This tab is connected to [master]: a database can't be deleted while you're using it.",
            "-- =============================================================================",
            $"DECLARE @ConfirmName sysname = N'';   -- type here: {database}",
            "",
            $"IF @ConfirmName <> {literal}",
            "BEGIN",
            "    RAISERROR(N'Not deleted: type the database name into @ConfirmName to confirm.', 16, 1);",
            "    RETURN;",
            "END;",
            "",
        ]);

        if (isAzureSqlDatabase)
        {
            lines.Add("-- Azure SQL Database disconnects other sessions itself when the database is deleted.");
        }
        else
        {
            lines.Add("-- Disconnect everyone else (their open transactions are rolled back). Without this, DROP fails with");
            lines.Add("-- \"database is in use\" while any other session, including QueryDesk's own explorer, is using it.");
            lines.Add($"ALTER DATABASE {quoted} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;");
        }

        lines.AddRange(
        [
            "",
            $"DROP DATABASE {quoted};",
            "PRINT N'Database deleted. Refresh the Explorer to update the list.';",
            "GO",
            "",
        ]);

        return new ObjectTemplate("Delete Database…", string.Join("\r\n", lines), Database: "master");
    }

    // ------------------------------------------------------------------ Table

    internal static readonly ObjectTemplate NewTable = new("New Table…", """
        -- =============================================================================
        -- New table
        --   1. Rename [dbo].[NewTable] and the constraint names that contain "NewTable".
        --   2. Add, change or remove columns. Every table should have a primary key.
        --   3. Press F5 to create it, then refresh the Tables folder.
        -- Tips:
        --   - nvarchar stores any language; varchar only stores the database code page.
        --   - Prefer datetime2 over datetime (wider range, choosable precision).
        --   - Name defaults and constraints yourself so scripts are the same on every server.
        -- =============================================================================
        CREATE TABLE [dbo].[NewTable]
        (
            [Id]          int IDENTITY(1,1) NOT NULL,
            [Name]        nvarchar(100)     NOT NULL,
            [Description] nvarchar(500)     NULL,
            [IsActive]    bit               NOT NULL CONSTRAINT [DF_NewTable_IsActive]  DEFAULT (1),
            [CreatedAt]   datetime2(0)      NOT NULL CONSTRAINT [DF_NewTable_CreatedAt] DEFAULT (SYSUTCDATETIME()),
            CONSTRAINT [PK_NewTable] PRIMARY KEY CLUSTERED ([Id] ASC)
        );
        GO

        -- Optional: link to another table (the referenced column must be its primary key or unique).
        -- ALTER TABLE [dbo].[NewTable] ADD CONSTRAINT [FK_NewTable_Parent]
        --     FOREIGN KEY ([ParentId]) REFERENCES [dbo].[Parent] ([Id]);
        -- GO

        -- Optional: index the columns you often filter, join or sort on.
        -- CREATE NONCLUSTERED INDEX [IX_NewTable_Name] ON [dbo].[NewTable] ([Name] ASC);
        -- GO

        """);

    // ------------------------------------------------------------------ View

    internal static readonly ObjectTemplate NewView = new("New View…", """
        -- =============================================================================
        -- New view: a saved SELECT you can query like a table.
        --   1. Rename [dbo].[vw_NewView].
        --   2. Replace the SELECT with your query.
        --   3. Press F5. Running it again updates the view (CREATE OR ALTER).
        -- Notes:
        --   - A view can't take parameters. Need parameters? Use an inline table-valued function.
        --   - ORDER BY isn't allowed in a view (without TOP); sort in the query that uses it.
        --   - List columns explicitly instead of SELECT * so the view doesn't break when the table changes.
        -- =============================================================================
        CREATE OR ALTER VIEW [dbo].[vw_NewView]
        AS
        SELECT
            o.[name]        AS [ObjectName],
            o.[type_desc]   AS [ObjectType],
            o.[create_date] AS [CreatedAt]
        FROM sys.objects AS o          -- replace with your own table(s)
        WHERE o.[is_ms_shipped] = 0;
        GO

        -- Try it:
        -- SELECT * FROM [dbo].[vw_NewView];

        """);

    // ------------------------------------------------------------------ Stored procedure

    internal static readonly ObjectTemplate NewProcedure = new("New Stored Procedure…", """
        -- =============================================================================
        -- New stored procedure
        --   1. Rename [dbo].[usp_NewProcedure] and its parameters.
        --   2. Write the body between BEGIN and END.
        --   3. Press F5. Running it again updates the procedure (CREATE OR ALTER).
        -- Notes:
        --   - Parameters with a default (= NULL) are optional when calling.
        --   - SET NOCOUNT ON stops "(n rows affected)" messages that some clients mistake for results.
        --   - Changing data in several tables? Uncomment the TRY/CATCH + transaction pattern below.
        -- =============================================================================
        CREATE OR ALTER PROCEDURE [dbo].[usp_NewProcedure]
            @Id   int,
            @Name nvarchar(100) = NULL      -- optional parameter
        AS
        BEGIN
            SET NOCOUNT ON;

            SELECT @Id AS [Id], @Name AS [Name];

            -- BEGIN TRY
            --     BEGIN TRANSACTION;
            --
            --     -- INSERT / UPDATE / DELETE statements here
            --
            --     COMMIT TRANSACTION;
            -- END TRY
            -- BEGIN CATCH
            --     IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
            --     THROW;   -- re-raise the original error to the caller
            -- END CATCH;
        END;
        GO

        -- Try it:
        -- EXEC [dbo].[usp_NewProcedure] @Id = 1, @Name = N'Test';

        """);

    // ------------------------------------------------------------------ Functions

    internal static readonly ObjectTemplate NewScalarFunction = new("New Scalar Function…", """
        -- =============================================================================
        -- New scalar function: returns a single value (number, text, date, ...).
        --   1. Rename [dbo].[fn_NewScalarFunction], its parameter and the RETURNS type.
        --   2. Write the calculation and RETURN the result.
        --   3. Press F5. Running it again updates the function (CREATE OR ALTER).
        -- Notes:
        --   - Functions can't change data (no INSERT/UPDATE/DELETE on tables) or use TRY/CATCH.
        --   - Called in a SELECT, a scalar function runs once per row and can slow big queries.
        --     For logic that reads tables, an inline table-valued function is usually faster.
        --   - Always call it with its schema: [dbo].[fn_NewScalarFunction](...).
        -- =============================================================================
        CREATE OR ALTER FUNCTION [dbo].[fn_NewScalarFunction]
        (
            @Value int
        )
        RETURNS int
        AS
        BEGIN
            DECLARE @Result int = @Value * 2;
            RETURN @Result;
        END;
        GO

        -- Try it:
        -- SELECT [dbo].[fn_NewScalarFunction](21) AS [Result];

        """);

    internal static readonly ObjectTemplate NewInlineFunction = new("New Inline Table-valued Function…", """
        -- =============================================================================
        -- New inline table-valued function: a parameterised view (a single SELECT).
        --   1. Rename [dbo].[fn_NewInlineFunction] and its parameters.
        --   2. Replace the SELECT. The function body must be exactly one SELECT statement.
        --   3. Press F5. Running it again updates the function (CREATE OR ALTER).
        -- Notes:
        --   - The fastest kind of table function: SQL Server optimises it as part of the calling query.
        --   - Use it with FROM, JOIN or CROSS APPLY like a table.
        -- =============================================================================
        CREATE OR ALTER FUNCTION [dbo].[fn_NewInlineFunction]
        (
            @NameStartsWith nvarchar(100)
        )
        RETURNS TABLE
        AS
        RETURN
        (
            SELECT o.[name] AS [ObjectName], o.[type_desc] AS [ObjectType]
            FROM sys.objects AS o          -- replace with your own table(s)
            WHERE o.[name] LIKE @NameStartsWith + N'%'
        );
        GO

        -- Try it:
        -- SELECT * FROM [dbo].[fn_NewInlineFunction](N'sys');

        """);

    internal static readonly ObjectTemplate NewMultiStatementFunction = new("New Multi-statement Table-valued Function…", """
        -- =============================================================================
        -- New multi-statement table-valued function: builds a result table step by step.
        --   1. Rename [dbo].[fn_NewTableFunction], its parameters and the @Result columns.
        --   2. Fill @Result with INSERT statements, then RETURN.
        --   3. Press F5. Running it again updates the function (CREATE OR ALTER).
        -- Notes:
        --   - Use this only when the result can't be written as a single SELECT; an inline
        --     table-valued function is faster because the optimiser can see inside it.
        --   - Functions can't change data in real tables, only in their own @Result table.
        -- =============================================================================
        CREATE OR ALTER FUNCTION [dbo].[fn_NewTableFunction]
        (
            @Count int
        )
        RETURNS @Result TABLE
        (
            [Number] int    NOT NULL,
            [Square] bigint NOT NULL
        )
        AS
        BEGIN
            DECLARE @i int = 1;
            WHILE @i <= @Count
            BEGIN
                INSERT INTO @Result ([Number], [Square]) VALUES (@i, CAST(@i AS bigint) * @i);
                SET @i += 1;
            END;

            RETURN;
        END;
        GO

        -- Try it:
        -- SELECT * FROM [dbo].[fn_NewTableFunction](5);

        """);

    // ------------------------------------------------------------------ Triggers

    internal static ObjectTemplate TriggerOnTable(string schema, string table, bool fromFolder)
    {
        var s = TableScripter.Quote(schema);
        var t = TableScripter.Quote(table);
        var name = TableScripter.Quote($"trg_{table}_AfterChange");
        var step1 = fromFolder
            ? "--   1. Replace [dbo].[SomeTable] with your table (the trigger's schema must match the table's),\r\n--      and rename the trigger."
            : "--   1. Rename the trigger if you like, and remove the events (INSERT, UPDATE, DELETE) you don't need.";

        var title = fromFolder ? "New Trigger (AFTER)…" : $"New Trigger on {table}…";
        return new ObjectTemplate(title, $$"""
            -- =============================================================================
            -- New AFTER trigger: runs automatically after INSERT / UPDATE / DELETE on a table.
            {{step1}}
            --   2. Write the logic using the special tables:
            --        inserted = new row values (INSERT, UPDATE)
            --        deleted  = old row values (UPDATE, DELETE)
            --   3. Press F5. Running it again updates the trigger (CREATE OR ALTER).
            -- Notes:
            --   - A trigger fires ONCE PER STATEMENT, not once per row. An UPDATE of 500 rows fires it once
            --     with 500 rows in inserted/deleted, so never assume a single row.
            --   - The trigger runs inside the caller's transaction: keep it short, and THROW to reject a change.
            -- =============================================================================
            CREATE OR ALTER TRIGGER {{s}}.{{name}}
            ON {{s}}.{{t}}
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;

                IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;   -- the statement changed no rows

                -- Which operation fired the trigger?
                -- DECLARE @Action char(1) =
                --     CASE WHEN EXISTS (SELECT 1 FROM inserted) AND EXISTS (SELECT 1 FROM deleted) THEN 'U'
                --          WHEN EXISTS (SELECT 1 FROM inserted) THEN 'I'
                --          ELSE 'D' END;

                -- Example: write an audit row per changed row
                -- INSERT INTO [dbo].[AuditLog] ([TableName], [Action], [ChangedAt])
                -- SELECT N'{{table.Replace("'", "''")}}', @Action, SYSUTCDATETIME()
                -- FROM inserted;
            END;
            GO

            """);
    }

    internal static readonly ObjectTemplate NewInsteadOfTrigger = new("New Trigger (INSTEAD OF)…", """
        -- =============================================================================
        -- New INSTEAD OF trigger: replaces an INSERT / UPDATE / DELETE with your own logic.
        -- Mostly used to make a view that joins several tables accept inserts or updates.
        --   1. Replace [dbo].[vw_SomeView] with your view (or table) and rename the trigger.
        --   2. Write what should happen instead, using the inserted / deleted tables.
        --   3. Press F5. Running it again updates the trigger (CREATE OR ALTER).
        -- Notes:
        --   - The original statement does NOT run; only your code does.
        --   - Like all triggers it fires once per statement: handle many rows in inserted/deleted.
        -- =============================================================================
        CREATE OR ALTER TRIGGER [dbo].[trg_vw_SomeView_InsteadOfInsert]
        ON [dbo].[vw_SomeView]
        INSTEAD OF INSERT
        AS
        BEGIN
            SET NOCOUNT ON;

            INSERT INTO [dbo].[SomeTable] ([Name])
            SELECT i.[Name]
            FROM inserted AS i;
        END;
        GO

        """);

    // ------------------------------------------------------------------ Index

    internal static ObjectTemplate IndexOnTable(string schema, string table)
    {
        var target = $"{TableScripter.Quote(schema)}.{TableScripter.Quote(table)}";
        var name = TableScripter.Quote($"IX_{table}_ColumnName");
        return new ObjectTemplate($"New Index on {table}…", $$"""
            -- =============================================================================
            -- New index on {{target}}: speeds up queries that filter, join or sort on its columns.
            --   1. Replace [ColumnName] with the column(s) you search by, most selective first,
            --      and rename the index to match (IX_<Table>_<Columns> is a common convention).
            --   2. Optionally INCLUDE extra columns the query returns, so it never has to read the table.
            --   3. Press F5. On a large, busy table consider ONLINE = ON (Enterprise / Azure SQL).
            -- Notes:
            --   - Every index speeds up reads but slows down writes; add the ones your queries need.
            --   - Use CREATE UNIQUE NONCLUSTERED INDEX to also enforce uniqueness.
            -- =============================================================================
            CREATE NONCLUSTERED INDEX {{name}}
            ON {{target}} ([ColumnName] ASC)
            -- INCLUDE ([OtherColumn])
            -- WHERE [ColumnName] IS NOT NULL        -- filtered index: only index some rows
            -- WITH (ONLINE = ON)
            ;
            GO

            """);
    }
}
