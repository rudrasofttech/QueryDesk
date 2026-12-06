using QueryDesk.Core.Models;
using QueryDesk.Providers.SqlServer;

namespace QueryDesk.Tests;

public class SqlObjectTemplatesTests
{
    private static ExplorerNode Folder(ExplorerFolder folder) =>
        new(ExplorerNodeKind.Folder, folder.ToString()) { Folder = folder, Database = "db", HasChildren = true };

    [Theory]
    [InlineData(ExplorerFolder.Tables, 1)]
    [InlineData(ExplorerFolder.Views, 1)]
    [InlineData(ExplorerFolder.StoredProcedures, 1)]
    [InlineData(ExplorerFolder.Functions, 3)]
    [InlineData(ExplorerFolder.Triggers, 2)]
    [InlineData(ExplorerFolder.SystemDatabases, 0)]
    public void Each_folder_offers_its_own_templates(ExplorerFolder folder, int expected)
    {
        Assert.Equal(expected, SqlObjectTemplates.For(Folder(folder)).Count);
    }

    [Fact]
    public void A_specific_table_offers_trigger_and_index_with_its_name_filled_in()
    {
        var table = new ExplorerNode(ExplorerNodeKind.Table, "Order]Lines") { Schema = "sales", Database = "db" };

        var templates = SqlObjectTemplates.For(table);

        Assert.Equal(2, templates.Count);
        Assert.True(templates[0].Script.Contains("ON [sales].[Order]]Lines]"), templates[0].Script);
        Assert.True(templates[0].Script.Contains("CREATE OR ALTER TRIGGER [sales].[trg_Order]]Lines_AfterChange]"), templates[0].Script);
        Assert.True(templates[1].Script.Contains("ON [sales].[Order]]Lines] ([ColumnName] ASC)"), templates[1].Script);
    }

    [Fact]
    public void Other_nodes_offer_no_templates()
    {
        Assert.Empty(SqlObjectTemplates.For(new ExplorerNode(ExplorerNodeKind.StoredProcedure, "p") { Schema = "dbo" }));
        Assert.Empty(SqlObjectTemplates.For(new ExplorerNode(ExplorerNodeKind.Column, "c")));
    }

    // ---------------- Databases ----------------

    private static ExplorerNode Database(string name) => new(ExplorerNodeKind.Database, name) { Database = name, HasChildren = true };

    [Fact]
    public void Server_root_offers_new_database()
    {
        var templates = SqlObjectTemplates.For(null);
        Assert.Equal("New Database…", Assert.Single(templates).Title);
        Assert.Equal("master", templates[0].Database);
    }

    [Fact]
    public void User_database_offers_new_and_delete_but_system_databases_cannot_be_deleted()
    {
        Assert.Equal(new[] { "New Database…", "Delete Database…" }, SqlObjectTemplates.For(Database("emcdev")).Select(t => t.Title));
        foreach (var system in new[] { "master", "model", "msdb", "tempdb", "MASTER" })
        {
            Assert.Equal(new[] { "New Database…" }, SqlObjectTemplates.For(Database(system)).Select(t => t.Title));
        }
    }

    [Fact]
    public void Delete_database_is_guarded_by_a_typed_confirmation_in_a_single_batch()
    {
        var script = SqlObjectTemplates.DeleteDatabase("emc'dev]x", isAzureSqlDatabase: false).Script;

        Assert.True(script.Contains("DECLARE @ConfirmName sysname = N'';"), script);
        Assert.True(script.Contains("IF @ConfirmName <> N'emc''dev]x'"), script);
        Assert.True(script.Contains("RETURN;"), script);
        Assert.True(script.Contains("DROP DATABASE [emc'dev]]x];"), script);

        // The guard only protects the DROP if both are in the same batch: GO would end the batch and let DROP run.
        var batches = TSqlBatchSplitter.Split(script);
        var guarded = Assert.Single(batches, b => b.Text.Contains("DROP DATABASE"));
        Assert.True(guarded.Text.Contains("IF @ConfirmName"), "DROP must be in the same batch as the confirmation check");
        Assert.True(guarded.Text.IndexOf("RETURN;") < guarded.Text.IndexOf("DROP DATABASE"));
    }

    [Fact]
    public void Delete_database_disconnects_other_sessions_on_sql_server_but_not_on_azure()
    {
        Assert.True(SqlObjectTemplates.DeleteDatabase("db", isAzureSqlDatabase: false).Script.Contains("SET SINGLE_USER WITH ROLLBACK IMMEDIATE"));
        Assert.False(SqlObjectTemplates.DeleteDatabase("db", isAzureSqlDatabase: true).Script.Contains("SINGLE_USER"));
    }

    [Fact]
    public void New_database_on_azure_sets_a_service_tier_and_warns_about_billing()
    {
        var azure = SqlObjectTemplates.NewDatabase(isAzureSqlDatabase: true).Script;
        Assert.True(azure.Contains("SERVICE_OBJECTIVE = 'Basic'") && azure.Contains("BILLED"), azure);

        var onPrem = SqlObjectTemplates.NewDatabase(isAzureSqlDatabase: false).Script;
        Assert.True(onPrem.Contains("CREATE DATABASE [NewDatabase];") && !onPrem.Contains("SERVICE_OBJECTIVE"), onPrem);
        Assert.True(onPrem.Contains(@"FILENAME = N'D:\SqlData\NewDatabase.mdf'"), onPrem);
    }

    [Fact]
    public void Every_template_is_runnable_and_documented()
    {
        var all = new[]
        {
            ExplorerFolder.Tables, ExplorerFolder.Views, ExplorerFolder.StoredProcedures,
            ExplorerFolder.Functions, ExplorerFolder.Triggers,
        }.SelectMany(f => SqlObjectTemplates.For(Folder(f)))
         .Concat(SqlObjectTemplates.For(new ExplorerNode(ExplorerNodeKind.Table, "T") { Schema = "dbo" }))
         .ToList();

        Assert.Equal(10, all.Count);
        foreach (var template in all)
        {
            Assert.True(template.Title.StartsWith("New ") && template.Title.EndsWith('…'), template.Title);
            Assert.Null(template.Database); // object templates open in the clicked node's database
            Assert.True(template.Script.TrimStart().StartsWith("-- ===="), $"{template.Title}: missing direction comments");
            Assert.False(template.Script.Contains("<") && template.Script.Contains(",>"), $"{template.Title}: has SSMS-style placeholders");
            Assert.True(template.Script.TrimEnd().EndsWith("GO") || template.Script.Contains("\nGO"), $"{template.Title}: no GO");

            // The statement that creates the object must be in its own batch (CREATE VIEW/PROC/FUNCTION/TRIGGER require it).
            var batches = TSqlBatchSplitter.Split(template.Script);
            Assert.True(batches.Any(b => b.Text.Contains("CREATE ")), $"{template.Title}: no CREATE batch");
        }
    }

    [Fact]
    public void Code_objects_use_create_or_alter_but_tables_use_create_table()
    {
        Assert.True(SqlObjectTemplates.For(Folder(ExplorerFolder.Tables))[0].Script.Contains("CREATE TABLE [dbo].[NewTable]"));
        foreach (var folder in new[] { ExplorerFolder.Views, ExplorerFolder.StoredProcedures, ExplorerFolder.Functions, ExplorerFolder.Triggers })
        {
            foreach (var template in SqlObjectTemplates.For(Folder(folder)))
            {
                Assert.True(template.Script.Contains("CREATE OR ALTER "), template.Title);
            }
        }
    }
}
