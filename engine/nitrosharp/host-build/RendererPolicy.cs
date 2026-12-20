// Only device initialization may fall back. Do not hide content or script errors
// behind a second attempt to load the same game.
internal static class RendererPolicy
{
    public static T Create<T>(bool preferGles, Func<T> vulkan, Func<T> gles, Action<string> log)
    {
        var first = preferGles ? gles : vulkan;
        var second = preferGles ? vulkan : gles;
        string primary = preferGles ? "GLES 3" : "Vulkan";
        string fallback = preferGles ? "Vulkan" : "GLES 3";
        try { return first(); }
        catch (Exception firstError)
        {
            log($"{primary} unavailable: {firstError.Message}; trying {fallback}");
            try { return second(); }
            catch (Exception secondError)
            {
                throw new InvalidOperationException(
                    $"No renderer: {primary}: {firstError.Message}; {fallback}: {secondError.Message}");
            }
        }
    }
}
