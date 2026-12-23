using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using Xunit;
using ZeroLog;

namespace NitroSharp.Tests;

/// <summary>Script built-ins and saves against a real <see cref="Sound"/>.</summary>
[Collection("RealMedia")]
public sealed partial class SaveTests
{
    private static readonly byte[] s_wav = Wav(seconds: 2);

    [Fact]
    public async System.Threading.Tasks.Task ScriptCallsChangeSpeedPanAndPosition()
    {
        await using var audio = new AudioContext(AudioDevice.Create(AudioBackend.OpenAL, AudioParameters.Default));
        using var game = new Harness(_root, """
            chapter main
            {
                SetFrequency("se", 0, 500, null);
                SetPan("se", 0, -1000, null);
                SetStream("se", 1000);
                SoundEffect("se", "Chorus", 100, 100, 0, 10);
            }
            """);
        World world = game.Host.World;
        Sound sound = AddSound(audio, world, "se", NsAudioKind.SoundEffect);
        world.BeginFrame();

        // The real built-ins, on the one part of the game context they need here.
        var context = (GameContext)RuntimeHelpers.GetUninitializedObject(typeof(GameContext));
        Set(context, nameof(GameContext.World), world);
        var builtins = new Builtins(context);
        NsScriptThreadState script = game.Vm.CreateThread("game", "main")!.Value;
        for (int i = 0; i < 20 && !script.IsFinished; i++) { game.Vm.Tick(ref script, builtins); }

        Assert.Empty(game.Errors);
        Assert.Equal(0.5f, sound.PlaybackRate, precision: 3);
        Assert.Equal(-1.0f, sound.Pan, precision: 3);
        Assert.Equal([100, 100, 0, 10], sound.Effect!.Parameters);
        sound.Play();
        Assert.InRange(sound.Elapsed.TotalMilliseconds, 990, 1100);

        static void Set(object target, string property, object value)
            => target.GetType()
                .GetField($"<{property}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(target, value);
    }

    [Fact]
    public async System.Threading.Tasks.Task LoopedMusicIsFinishedOnlyOnceItHasFadedToSilence()
    {
        await using var audio = new AudioContext(AudioDevice.Create(AudioBackend.OpenAL, AudioParameters.Default));
        using var game = new Harness(_root);
        Sound music = AddSound(audio, game.Host.World, "bgm", NsAudioKind.BackgroundMusic);
        music.Stream.ToggleLooping(true);
        music.Play();
        Assert.False(music.IsMediaFinished);

        music.AnimateVolume(0, TimeSpan.FromMilliseconds(100));
        Assert.False(music.IsMediaFinished);
        music.Advance(0); // An animation starts on its first frame.
        music.Advance(200);
        Assert.True(music.IsMediaFinished);

        // A paused sound is resumed later.
        music.Pause();
        Assert.False(music.IsMediaFinished);
    }

    [Fact]
    public async System.Threading.Tasks.Task LoadRestartsTheMusicButNotAOneShot()
    {
        await using var audio = new AudioContext(AudioDevice.Create(AudioBackend.OpenAL, AudioParameters.Default));
        using var game = new Harness(_root);
        Log log = LogManager.GetLogger("test");
        game.Saves.RegisterEntity(Sound.EntityKind, (name, parent, reader)
            => Sound.Load(name, parent, reader, audio, _ => new MemoryStream(s_wav, writable: false), log));
        World world = game.Host.World;
        Sound music = AddSound(audio, world, "bgm", NsAudioKind.BackgroundMusic);
        music.Stream.ToggleLooping(true);
        music.Play();
        music.Effect = AudioEffect.TryCreate("Echo", [60, 70, 170, 170]);
        // Saved in the middle of a fade: the load takes its end.
        music.AnimateVolume(0.25f, TimeSpan.FromSeconds(30));
        Sound effect = AddSound(audio, world, "se", NsAudioKind.SoundEffect);
        effect.Play();
        world.BeginFrame();
        Assert.True(game.Saves.Save(1));

        Assert.True(game.Saves.Load(1));

        Thread main = game.Host.World.MainProcess.MainThread;
        var restoredMusic = Assert.IsType<Sound>(main.TryGetChild(EntityName.Parse("bgm")));
        var restoredEffect = Assert.IsType<Sound>(main.TryGetChild(EntityName.Parse("se")));
        Assert.NotSame(music, restoredMusic);
        Assert.False(music.Stream.IsPlaying);
        restoredMusic.Advance(16);
        restoredEffect.Advance(16);
        Assert.True(restoredMusic.IsMediaPlaying);
        Assert.True(restoredMusic.Stream.Looping);
        Assert.Equal(0.25f, restoredMusic.Volume, precision: 3);
        Assert.False(restoredEffect.IsMediaPlaying);
        Assert.Equal(music.Effect, restoredMusic.Effect);
        Assert.Null(restoredEffect.Effect);
        restoredMusic.Dispose();
        restoredEffect.Dispose();
    }

    private static Sound AddSound(AudioContext audio, World world, string name, NsAudioKind kind)
        => world.AddEntity(new Sound(
            EntityName.Parse(name), world.MainProcess.MainThread, kind,
            () => new MemoryStream(s_wav, writable: false), audio, LogManager.GetLogger("test"))
        {
            SourcePath = "sound/" + name
        });

    private static byte[] Wav(int seconds)
    {
        const int rate = 44100;
        int size = rate * seconds * 4;
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + size);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(rate);
        writer.Write(rate * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(size);
        writer.Write(new byte[size]);
        writer.Flush();
        return stream.ToArray();
    }
}
