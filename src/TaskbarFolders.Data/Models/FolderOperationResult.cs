namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// Outcome of a folder management operation (create, rename, icon change, or delete).
    /// </summary>
    public sealed class FolderOperationResult
    {
        public bool Success { get; private set; }
        public bool Cancelled { get; private set; }
        public string ErrorMessage { get; private set; }
        public FolderSnapshot Folder { get; private set; }

        private FolderOperationResult(bool success, bool cancelled, string errorMessage, FolderSnapshot folder)
        {
            Success = success;
            Cancelled = cancelled;
            ErrorMessage = errorMessage ?? string.Empty;
            Folder = folder;
        }

        public static FolderOperationResult Ok(FolderSnapshot folder)
        {
            return new FolderOperationResult(true, false, string.Empty, folder);
        }

        public static FolderOperationResult Cancel()
        {
            return new FolderOperationResult(false, true, string.Empty, null);
        }

        public static FolderOperationResult Fail(string errorMessage)
        {
            return new FolderOperationResult(false, false, errorMessage, null);
        }
    }
}
