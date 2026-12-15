using TaskbarFolders.Data.Models;

namespace TaskbarFolders.Data.Services
{
    /// <summary>
    /// Abstracts folder deletion so production uses the Windows Recycle Bin while tests can isolate side effects.
    /// </summary>
    public interface IDirectoryDeleter
    {
        FolderOperationResult DeleteDirectory(string fullPath);
    }
}
