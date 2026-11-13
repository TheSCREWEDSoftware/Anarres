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
        string? admin = await Dialogs.PromptAsync(owner, "Create " + database,
                                                  user + " isn't allowed to create or use " + database + ". An " +
                                                  "account that may (such as root) can create it and give " + user +
                                                  " every right on it, as AzerothCore does for acore_world." +
                                                  "\n\nAdmin account:", "root");
        if (string.IsNullOrWhiteSpace(admin))
            return null;
        string? password = await Dialogs.PromptAsync(owner, "Create " + database,
                                                     "Password for " + admin.Trim() + " (used once, not saved):",
                                                     password: true);
        if (password == null)
            return null;
        try
        {
            List<string> hosts = await MySqlDbcStore.CreateForUserAsync(
                new MySqlSettings(host, port, admin.Trim(), password, database), database, user);
            if (hosts.Count == 0)
            {
                await Dialogs.MessageAsync(owner, "No rights given", database + " was made, but no account called " +
                                                                     user + " was found to give rights to.");
                return null;
            }

            return "Created " + database + " and gave " + user + "@" + string.Join(", " + user + "@", hosts) +
                   " every right on it.";
        }
        catch (System.Data.Common.DbException exception)
        {
            await Dialogs.MessageAsync(owner, "Not created", database + " couldn't be created: " + exception.Message);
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
