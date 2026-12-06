using QueryDesk.Core.Models;
using QueryDesk.Providers.SqlServer;

namespace QueryDesk.Tests;

public class TableScripterTests
{
    private static TableDefinition Orders() => new(
        Schema: "sales",
        Name: "Orders",
        UsesAnsiNulls: true,
        Columns:
        [
            new TableColumn("OrderId", "int", IsNullable: false, IsIdentity: true, IdentitySeed: "1", IdentityIncrement: "1"),
            new TableColumn("CustomerId", "int", IsNullable: false),
            new TableColumn("Total", "decimal(18,2)", IsNullable: false, DefaultName: "DF_Orders_Total", DefaultDefinition: "((0))"),
            new TableColumn("Notes", "nvarchar(max)", IsNullable: true, Collation: "Latin1_General_CI_AS"),
            new TableColumn("TotalWithTax", "", IsNullable: true, ComputedDefinition: "([Total]*(1.18))", IsPersisted: true),
            new TableColumn("RowVer", "rowversion", IsNullable: false),
        ],
        Indexes:
        [
            new TableIndex("PK_Orders", IsClustered: true, IsPrimaryKey: true, IsUniqueConstraint: false, IsUnique: true, Filter: null,
                [new IndexColumn("OrderId")]),
            new TableIndex("IX_Orders_Customer", IsClustered: false, IsPrimaryKey: false, IsUniqueConstraint: false, IsUnique: false,
                Filter: "([Total]>(0))", [new IndexColumn("CustomerId"), new IndexColumn("Total", Descending: true), new IndexColumn("Notes", Included: true)]),
        ],
        Checks: [new CheckConstraint("CK_Orders_Total", "([Total]>=(0))")],
        ForeignKeys:
        [
            new ForeignKey("FK_Orders_Customers", "sales", "Customers", [new ForeignKeyColumn("CustomerId", "CustomerId")], OnDelete: "CASCADE"),
        ]);

    [Fact]
    public void Create_table_includes_columns_keys_defaults_and_checks()
    {
        var script = TableScripter.ScriptCreate(Orders());

        Assert.True(script.Contains("CREATE TABLE [sales].[Orders]"), script);
        Assert.True(script.Contains("    [OrderId] int IDENTITY(1,1) NOT NULL,"), script);
        Assert.True(script.Contains("[Total] decimal(18,2) NOT NULL CONSTRAINT [DF_Orders_Total] DEFAULT ((0))"), script);
        Assert.True(script.Contains("[Notes] nvarchar(max) COLLATE Latin1_General_CI_AS NULL"), script);
        Assert.True(script.Contains("[TotalWithTax] AS ([Total]*(1.18)) PERSISTED"), script);
        Assert.True(script.Contains("CONSTRAINT [PK_Orders] PRIMARY KEY CLUSTERED ([OrderId] ASC)"), script);
        Assert.True(script.Contains("    CONSTRAINT [CK_Orders_Total] CHECK ([Total]>=(0))\r\n);"), script); // last line, no trailing comma
    }

    [Fact]
    public void Foreign_keys_and_indexes_follow_the_table_as_separate_batches()
    {
        var script = TableScripter.ScriptCreate(Orders());

        Assert.True(script.Contains("ALTER TABLE [sales].[Orders] ADD CONSTRAINT [FK_Orders_Customers] FOREIGN KEY ([CustomerId])\r\n    REFERENCES [sales].[Customers] ([CustomerId])\r\n    ON DELETE CASCADE;"), script);
        Assert.True(script.Contains("CREATE NONCLUSTERED INDEX [IX_Orders_Customer] ON [sales].[Orders] ([CustomerId] ASC, [Total] DESC) INCLUDE ([Notes]) WHERE ([Total]>(0));"), script);
        Assert.True(script.IndexOf("CREATE TABLE", StringComparison.Ordinal) < script.IndexOf("ALTER TABLE", StringComparison.Ordinal));
        Assert.Equal(5, TSqlBatchSplitter.Split(script).Count); // SET, SET, CREATE TABLE, FK, index
    }

    [Fact]
    public void Insert_and_update_skip_identity_computed_and_rowversion_columns()
    {
        var insert = TableScripter.ScriptInsert(Orders());
        var update = TableScripter.ScriptUpdate(Orders());

        foreach (var script in new[] { insert, update })
        {
            Assert.False(script.Contains("[OrderId]"), script);
            Assert.False(script.Contains("[TotalWithTax]"), script);
            Assert.False(script.Contains("[RowVer]"), script);
            Assert.True(script.Contains("<CustomerId, int,>"), script);
        }

        Assert.True(update.Contains("WHERE <Search Conditions,,>;"), update);
    }

    [Fact]
    public void Select_lists_every_column_and_delete_has_a_where_placeholder()
    {
        var select = TableScripter.ScriptSelect(Orders());
        Assert.True(select.Contains("    [OrderId],\r\n") && select.Contains("    [RowVer]\r\nFROM [sales].[Orders];"), select);
        Assert.Equal("DELETE FROM [sales].[Orders]\r\nWHERE <Search Conditions,,>;\r\n", TableScripter.ScriptDelete(Orders()));
    }

    [Fact]
    public void Table_with_only_generated_columns_inserts_default_values()
    {
        var table = new TableDefinition("dbo", "Log", true, [new TableColumn("Id", "int", false, IsIdentity: true)], [], [], []);
        Assert.Equal("INSERT INTO [dbo].[Log] DEFAULT VALUES;\r\n", TableScripter.ScriptInsert(table));
    }

    [Theory]
    [InlineData("nvarchar", (short)100, (byte)0, (byte)0, "nvarchar(50)")]
    [InlineData("varbinary", (short)-1, (byte)0, (byte)0, "varbinary(max)")]
    [InlineData("decimal", (short)9, (byte)18, (byte)2, "decimal(18,2)")]
    [InlineData("datetime2", (short)8, (byte)27, (byte)7, "datetime2(7)")]
    [InlineData("timestamp", (short)8, (byte)0, (byte)0, "rowversion")]
    [InlineData("int", (short)4, (byte)10, (byte)0, "int")]
    public void Formats_sql_types(string type, short maxLength, byte precision, byte scale, string expected)
    {
        Assert.Equal(expected, TableScripter.FormatType(type, maxLength, precision, scale));
    }

    [Fact]
    public void Tables_support_create_drop_and_dml_but_not_alter()
    {
        var table = new ExplorerNode(ExplorerNodeKind.Table, "Orders") { Schema = "sales" };
        Assert.True(table.Supports(ScriptAction.Create) && table.Supports(ScriptAction.Drop) && table.Supports(ScriptAction.Insert));
        Assert.False(table.Supports(ScriptAction.Alter));
        Assert.Equal("DROP TABLE IF EXISTS [sales].[Orders];\r\nGO\r\n", SqlModuleScripter.ScriptDrop(table));

        var proc = new ExplorerNode(ExplorerNodeKind.StoredProcedure, "p") { Schema = "dbo" };
        Assert.True(proc.Supports(ScriptAction.Alter));
        Assert.False(proc.Supports(ScriptAction.Select));
    }
}
