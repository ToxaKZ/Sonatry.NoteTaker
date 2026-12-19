namespace Sonatry.NoteTaker.Services;

public sealed record AppLaunchOptions(string ConfigurationPath, string? ModelPath = null, string? CaptureHelperPath = null)
{
    public static AppLaunchOptions Parse(string[] arguments)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sonatry", "NoteTaker");
        string config = Path.Combine(directory, "sonatry.json");
        string? model = null;
        string? helper = null;
        for (var index = 0; index < arguments.Length; index++)
        {
            var key = arguments[index];
            if (++index >= arguments.Length)
                throw new ArgumentException("Expected a path after " + key);
            var value = Path.GetFullPath(arguments[index]);
            switch (key)
            {
                case "--config":
                    config = value;
                    break;
                case "--model":
                    model = value;
                    break;
                case "--capture-helper":
                    helper = value;
                    break;
                default:
                    throw new ArgumentException("Unknown argument: " + key);
            }
        }
        return new(config, model, helper);
    }
}
