namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// Outcome of an application shortcut item management operation (add, reorder, rename, or remove).
    /// </summary>
    public sealed class ItemOperationResult
    {
        public bool Success { get; private set; }
        public bool Cancelled { get; private set; }
        public string ErrorMessage { get; private set; }
        public int AffectedCount { get; private set; }
        public string ResultingFileName { get; private set; }

        private ItemOperationResult(
            bool success,
            bool cancelled,
            string errorMessage,
            int affectedCount,
            string resultingFileName)
        {
            Success = success;
            Cancelled = cancelled;
            ErrorMessage = errorMessage ?? string.Empty;
            AffectedCount = affectedCount;
            ResultingFileName = resultingFileName;
        }

        public static ItemOperationResult Ok(int affectedCount, string resultingFileName)
        {
            return new ItemOperationResult(true, false, string.Empty, affectedCount, resultingFileName);
        }

        public static ItemOperationResult Ok(int affectedCount)
        {
            return Ok(affectedCount, null);
        }

        public static ItemOperationResult Cancel()
        {
            return new ItemOperationResult(false, true, string.Empty, 0, null);
        }

        public static ItemOperationResult Fail(string errorMessage)
        {
            return new ItemOperationResult(false, false, errorMessage, 0, null);
        }
    }
}
