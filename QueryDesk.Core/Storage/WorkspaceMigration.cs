namespace QueryDesk.Core.Storage;

public enum WorkspaceRestoreAction
{
    Skip,
    OpenPermanentFromDisk,
    OpenPermanentWithUnsavedText,
    OpenTemporaryFromDisk,
    MigrateUntitledToTemporary,
}

public static class WorkspaceMigration
{
    public static WorkspaceRestoreAction Decide(int workspaceVersion, WorkspaceTab tab, bool fileExists)
    {
        if (workspaceVersion >= 2 && tab.IsTemporary)
        {
            return fileExists ? WorkspaceRestoreAction.OpenTemporaryFromDisk : WorkspaceRestoreAction.Skip;
        }

        if (tab.FilePath is null)
        {
            return !string.IsNullOrEmpty(tab.UnsavedText)
                ? WorkspaceRestoreAction.MigrateUntitledToTemporary
                : WorkspaceRestoreAction.Skip;
        }

        if (tab.UnsavedText is not null)
        {
            return WorkspaceRestoreAction.OpenPermanentWithUnsavedText;
        }

        return fileExists ? WorkspaceRestoreAction.OpenPermanentFromDisk : WorkspaceRestoreAction.Skip;
    }
}