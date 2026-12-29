using Anarres.Core.Localization;
using Anarres.Core.Storage;
using Avalonia.Controls;

namespace Anarres.App;

// acore may not create databases: an admin account makes one and gives acore every right, as create_mysql.sql does
public static class DatabaseRights
{
    // Asks for the admin account; returns what happened for a status line, or null if nothing was made
    public static async Task<string?> CreateForUserAsync(Window owner, string host, int port, string user,
                                                         string database)
    {
        string? admin = await Dialogs.PromptAsync(owner, Tr.T("DB_RIGHTS.CREATE", ("database", database)),
                                                  Tr.T("DB_RIGHTS.NOT_ALLOWED", ("user", user),
                                                       ("database", database)) + "\n\n" +
                                                  Tr.T("DB_RIGHTS.ADMIN_ACCOUNT"), "root");
        if (string.IsNullOrWhiteSpace(admin))
            return null;
        string? password = await Dialogs.PromptAsync(owner, Tr.T("DB_RIGHTS.CREATE", ("database", database)),
                                                     Tr.T("DB_RIGHTS.PASSWORD_USED_ONCE_NOT", ("admin", admin.Trim())),
                                                     password: true);
        if (password == null)
            return null;
        try
        {
            List<string> hosts = await MySqlDbcStore.CreateForUserAsync(
                new MySqlSettings(host, port, admin.Trim(), password, database), database, user);
            if (hosts.Count == 0)
            {
                await Dialogs.MessageAsync(owner, Tr.T("DB_RIGHTS.NO_RIGHTS_GIVEN"),
                                           Tr.T("DB_RIGHTS.WAS_MADE_BUT_NO", ("database", database), ("user", user)));
                return null;
            }

            return Tr.T("DB_RIGHTS.CREATED", ("database", database),
                        ("accounts", Words.List(hosts.Select(host => user + "@" + host))));
        }
        catch (System.Data.Common.DbException exception)
        {
            await Dialogs.MessageAsync(owner, Tr.T("DB_RIGHTS.NOT_CREATED"),
                                       Tr.T("DB_RIGHTS.COULDN_CREATED", ("database", database),
                                            ("reason", exception.Message)));
            return null;
        }
    }

    // Checks the account may use the database, making it if allowed, else offers the admin route; false if it can't
    public static async Task<bool> EnsureAsync(Window owner, MySqlSettings target, TableNaming naming,
                                               Action<string> status)
    {
        try
        {
            await OpenAsync(target, naming);
            return true;
        }
        catch (Exception exception) when (MySqlDbcStore.IsCreateRefused(exception))
        {
            string? made = await CreateForUserAsync(owner, target.Host, target.Port, target.User, target.Database);
            if (made == null)
                return false;
            status(made);
            return true;
        }
    }

    private static async Task OpenAsync(MySqlSettings target, TableNaming naming)
    {
        try
        {
            using MySqlDbcStore store = await MySqlDbcStore.OpenAsync(target, naming, createDatabase: true);
        }
        catch (Exception exception) when (MySqlDbcStore.IsCreateRefused(exception))
        {
            // Not allowed to create databases, but it may exist and be ours to use already
            using MySqlDbcStore store = await MySqlDbcStore.OpenAsync(target, naming);
        }
    }
}
