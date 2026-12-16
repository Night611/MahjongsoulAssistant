using Android.Content;

namespace MahjongAssistant.Mobile;

internal static class CaptureRate
{
    private const string Key = "read-interval-ms";
    internal const int Fast = 230;
    internal const int Default = 600;
    internal const int Slow = 1000;

    internal static ISharedPreferences Settings(Context context) =>
        context.GetSharedPreferences("capture", FileCreationMode.Private)!;

    internal static int Read(ISharedPreferences settings) =>
        settings.GetInt(Key, Default) switch { Fast => Fast, Slow => Slow, _ => Default };

    internal static void Save(ISharedPreferences settings, int milliseconds)
    {
        if (Read(settings) == milliseconds) return;
        using var editor = settings.Edit()!;
        editor.PutInt(Key, milliseconds);
        editor.Apply();
    }
}
