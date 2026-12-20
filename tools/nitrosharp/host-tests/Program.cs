// Exercise the same selector as Session without a GPU, not a separate implementation.
foreach (bool preferGles in new[] { false, true })
{
    foreach (bool primaryFails in new[] { false, true })
    {
        var calls = new List<string>();
        string Open(string name)
        {
            calls.Add(name);
            if (primaryFails && calls.Count == 1) throw new NotSupportedException(name);
            return name;
        }
        string result = RendererPolicy.Create(preferGles, () => Open("Vulkan"), () => Open("GLES"), Console.WriteLine);
        string expected = preferGles ^ primaryFails ? "GLES" : "Vulkan";
        if (result != expected || calls.Count != (primaryFails ? 2 : 1))
            throw new Exception("Incorrect renderer selection");
        Console.WriteLine($"preferGles={preferGles} calls={string.Join(",", calls)} selected={result}");
    }
    try
    {
        RendererPolicy.Create<string>(preferGles, () => throw new Exception("missing-vk"),
            () => throw new Exception("missing-egl"), Console.WriteLine);
        throw new Exception("Both devices failed but no error was reported");
    }
    catch (InvalidOperationException error) when
        (error.Message.Contains("missing-vk") && error.Message.Contains("missing-egl"))
    {
        Console.WriteLine(error.Message);
    }
}

// Optional smoke check of the actual manifest and folder, including the script entry.
if (args.Length != 0)
{
    var profile = Profiles.Select(args[0]);
    if (profile.Name != args[1] || !File.Exists(Path.Combine(profile.ContentRoot, profile.ScriptRoot, profile.SysScripts.Startup)))
        throw new Exception("Unexpected host profile or missing startup script");
    Console.WriteLine($"Host profile={profile.Name} startup={profile.SysScripts.Startup}");
}
