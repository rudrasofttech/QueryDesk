using QueryDesk.Core.Models;
using QueryDesk.Providers.SqlServer;

namespace QueryDesk.Tests;

public class SqlModuleScripterTests
{
    [Theory]
    [InlineData("CREATE PROCEDURE dbo.p AS SELECT 1", "ALTER PROCEDURE dbo.p AS SELECT 1")]
    [InlineData("create proc dbo.p as select 1", "ALTER proc dbo.p as select 1")]
    [InlineData("CREATE   VIEW v AS SELECT 1", "ALTER   VIEW v AS SELECT 1")]
    [InlineData("CREATE OR ALTER FUNCTION f() RETURNS int AS BEGIN RETURN 1 END", "ALTER FUNCTION f() RETURNS int AS BEGIN RETURN 1 END")]
    [InlineData("CREATE TRIGGER t ON x AFTER INSERT AS SELECT 1", "ALTER TRIGGER t ON x AFTER INSERT AS SELECT 1")]
    public void Rewrites_only_the_leading_create(string definition, string expected)
    {
        Assert.Equal(expected, SqlModuleScripter.RewriteCreate(definition, "ALTER"));
    }

    [Fact]
    public void Skips_leading_comments_and_keeps_them()
    {
        const string definition = "-- Author: me\r\n/* history\r\n /* nested */ notes */\r\nCREATE PROCEDURE p AS\r\n-- CREATE PROCEDURE in a comment\r\nSELECT 'CREATE VIEW'";

        var result = SqlModuleScripter.RewriteCreate(definition, "ALTER");

        Assert.Equal(definition.Replace("\r\nCREATE PROCEDURE p AS", "\r\nALTER PROCEDURE p AS"), result);
    }

    [Fact]
    public void Leaves_text_unchanged_when_there_is_no_create_keyword()
    {
        Assert.Equal("SELECT 1", SqlModuleScripter.RewriteCreate("SELECT 1", "ALTER"));
        Assert.Equal("CREATE TABLE t (a int)", SqlModuleScripter.RewriteCreate("CREATE TABLE t (a int)", "ALTER"));
    }

    [Fact]
    public void Script_reapplies_the_module_settings_and_ends_with_go()
    {
        var script = SqlModuleScripter.Script("CREATE VIEW v AS SELECT 1\r\n\r\n", ScriptAction.CreateOrAlter, usesAnsiNulls: true, usesQuotedIdentifier: false);

        Assert.Equal("SET ANSI_NULLS ON\r\nGO\r\nSET QUOTED_IDENTIFIER OFF\r\nGO\r\nCREATE OR ALTER VIEW v AS SELECT 1\r\nGO\r\n", script);
        Assert.Equal(3, TSqlBatchSplitter.Split(script).Count); // runs as three batches
    }

    [Fact]
    public void Drop_uses_the_right_keyword_and_quotes_names()
    {
        var node = new ExplorerNode(ExplorerNodeKind.StoredProcedure, "odd]name") { Schema = "sales", Database = "db" };
        Assert.Equal("DROP PROCEDURE IF EXISTS [sales].[odd]]name];\r\nGO\r\n", SqlModuleScripter.ScriptDrop(node));
    }
}
