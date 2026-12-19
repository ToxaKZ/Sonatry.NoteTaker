namespace Sonatry.NoteTaker.ViewModels;

public static class UiText
{
    public static string Count(int count, string one, string few, string many)
    {
        var ending = count % 100 is >= 11 and <= 14 ? many : (count % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many
        };
        return $"{count} {ending}";
    }

    public static string Track(string id) => id switch
    {
        "file" or "audio" => "Аудиозапись",
        "macos-microphone" or "microphone" => "Микрофон",
        "macos-system" or "system" => "Звук компьютера",
        _ => id
    };
}
