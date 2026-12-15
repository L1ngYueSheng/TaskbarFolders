namespace TaskbarFolders.Launcher.Models
{
    /// <summary>
    /// Outcome of attempting to launch a shortcut or open its location.
    /// </summary>
    public sealed class LaunchResult
    {
        public bool Success { get; private set; }
        public bool UserCancelled { get; private set; }
        public string ErrorMessage { get; private set; }

        private LaunchResult(bool success, bool userCancelled, string errorMessage)
        {
            Success = success;
            UserCancelled = userCancelled;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public static LaunchResult Ok()
        {
            return new LaunchResult(true, false, string.Empty);
        }

        public static LaunchResult Cancelled()
        {
            return new LaunchResult(false, true, string.Empty);
        }

        public static LaunchResult Fail(string errorMessage)
        {
            return new LaunchResult(false, false, errorMessage);
        }
    }
}
