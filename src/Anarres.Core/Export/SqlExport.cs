using System.Globalization;
using System.Text;
using Anarres.Core.Dbc;
using Anarres.Core.Settings;
using Anarres.Core.Storage;

namespace Anarres.Core.Export;

// Empty number columns go out as NULL ("keep the .dbc value"); Clean keeps a 0 set on purpose as 0
public sealed record SqlNulls(DbcTable? Clean);

// A .sql file of rows for AzerothCore's world database, such as custom spells for spell_dbc
public static class SqlExport
{
    private const int ROWS_PER_INSERT = 200;

    // Tables whose number columns take NULL, since AzerothCore pull request 28021; the others refuse it
    public static readonly IReadOnlySet<string> NullableTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "spell_dbc"
    };

    // tableName defaults to the AzerothCore table, such as spell_dbc
    public static string Build(DbcTable table, IReadOnlyList<int> rows, string? tableName = null,
                               SqlNulls? nulls = null)
    {
        DbcDefinition definition = table.Definition;
        string name = tableName ?? (definition.Table.Length > 0 ? definition.Table : definition.Name);
        List<(string Name, DbcColumnType Type, int Cell)> columns = SqlDbcStore.SqlColumns(definition);
        string key = Quote(columns[0].Name);

        StringBuilder sql = new StringBuilder();
        sql.Append("-- ").Append(rows.Count).Append(rows.Count == 1 ? " row" : " rows").Append(" from ")
           .Append(definition.File).Append(" for ").Append(name).Append(", written by Anarres\n");
        if (rows.Count == 0)
            return sql.ToString();
        if (nulls != null && !NullableTables.Contains(name))
            nulls = null;
        if (nulls != null)
            sql.Append("-- Empty number columns are NULL: the worldserver keeps ").Append(definition.File)
               .Append("'s value for them\n");
        // The text below escapes with backslashes, which servers set to NO_BACKSLASH_ESCAPES would read wrongly
        sql.Append("SET @@SESSION.sql_mode = REPLACE(@@SESSION.sql_mode, 'NO_BACKSLASH_ESCAPES', '');\n");

        List<string> keys = rows.Select(row => Literal(table, row, columns[0], null)).ToList();
        for (int start = 0; start < keys.Count; start += ROWS_PER_INSERT)
            sql.Append("DELETE FROM ").Append(Quote(name)).Append(" WHERE ").Append(key).Append(" IN (")
               .Append(string.Join(", ", keys.Skip(start).Take(ROWS_PER_INSERT))).Append(");\n");

        string header = "INSERT INTO " + Quote(name) + " (" + string.Join(", ", columns.Select(c => Quote(c.Name))) +
                        ") VALUES\n";
        for (int start = 0; start < rows.Count; start += ROWS_PER_INSERT)
        {
            sql.Append(header);
            int end = Math.Min(rows.Count, start + ROWS_PER_INSERT);
            for (int i = start; i < end; ++i)
            {
                // The key, the first column, always has its value
                int row = rows[i];
                IEnumerable<string> values = columns.Select((column, index) => Literal(table, row, column,
                                                                                      index == 0 ? null : nulls));
                sql.Append('(').Append(string.Join(", ", values)).Append(i == end - 1 ? ");\n" : "),\n");
            }
        }

        return sql.ToString();
    }

    // A MySQL table for a file's rows, made only when missing, as Export makes it in a database
    public static string CreateTable(DbcDefinition definition, string name)
    {
        List<(string Name, DbcColumnType Type, int Cell)> columns = SqlDbcStore.SqlColumns(definition);
        List<string> parts = columns.Select(column => Quote(column.Name) + " " + MySqlDbcStore.MySqlType(column.Type) +
                                                      (column.Type == DbcColumnType.String ? string.Empty
                                                                                           : " NOT NULL DEFAULT 0"))
                                    .ToList();
        if (definition.HasKey || definition.IndexIsRowNumber)
            parts.Add("PRIMARY KEY (" + Quote(columns[0].Name) + ")");
        return "CREATE TABLE IF NOT EXISTS " + Quote(name) + " (\n  " + string.Join(",\n  ", parts) +
               "\n) DEFAULT CHARSET=utf8mb4;\n";
    }

    // What the project asks for: NULLs, with the clean file when there is one, or plain values
    public static SqlNulls? NullsFor(ProjectSettings settings, string file, DbcDefinitions definitions)
    {
        return settings.SqlEmptyAsNull ? new SqlNulls(DbcMerge.LoadSource(settings, file, definitions)) : null;
    }

    public static void Write(string path, DbcTable table, IReadOnlyList<int> rows, string? tableName = null,
                             SqlNulls? nulls = null)
    {
        string? folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);
        File.WriteAllText(path, Build(table, rows, tableName, nulls), new UTF8Encoding(false));
    }

    // A MySQL string literal with the characters that need it escaped
    public static string Text(string value)
    {
        StringBuilder literal = new StringBuilder(value.Length + 2);
        literal.Append('\'');
        foreach (char character in value)
        {
            switch (character)
            {
                case '\'':
                    literal.Append("\\'");
                    break;
                case '\\':
                    literal.Append("\\\\");
                    break;
                case '\0':
                    literal.Append("\\0");
                    break;
                case '\n':
                    literal.Append("\\n");
                    break;
                case '\r':
                    literal.Append("\\r");
                    break;
                case '\u001A':
                    literal.Append("\\Z");
                    break;
                default:
                    literal.Append(character);
                    break;
            }
        }

        return literal.Append('\'').ToString();
    }

    private static string Literal(DbcTable table, int row, (string Name, DbcColumnType Type, int Cell) column,
                                  SqlNulls? nulls)
    {
        if (column.Cell < 0)
            return row.ToString(CultureInfo.InvariantCulture);
        if (column.Type == DbcColumnType.String)
            return Text(table.GetString(row, column.Cell));
        if (nulls != null && table.Rows[row][column.Cell] == 0 && !ClearedOnPurpose(table, row, column.Cell, nulls))
            return "NULL";
        // MySQL has no literal for NaN or infinity
        if (column.Type == DbcColumnType.Float && !float.IsFinite(table.GetFloat(row, column.Cell)))
            return "0";
        return table.GetText(row, column.Cell);
    }

    // A 0 over a value the clean file has was set on purpose, and NULL would bring the old value back
    private static bool ClearedOnPurpose(DbcTable table, int row, int cell, SqlNulls nulls)
    {
        if (nulls.Clean == null)
            return false;
        int cleanRow = nulls.Clean.FindRow(table.Key(row));
        return cleanRow >= 0 && cell < nulls.Clean.Rows[cleanRow].Length && nulls.Clean.Rows[cleanRow][cell] != 0;
    }

    private static string Quote(string identifier)
    {
        return "`" + identifier.Replace("`", "``") + "`";
    }
}
