using System;
using System.IO.Pipelines;
using System.Threading.Tasks;
using NitroSharp.Media;
using NitroSharp.Media.NullAudio;
using NitroSharp.NsScript;
using Xunit;

namespace NitroSharp.Tests;

/// <summary>
/// MoviePlay bookkeeping. Thread.Wait only registers a wait and returns, so the
/// session object is what ends the movie: playback finishing, a skip key, or
/// the deadline. Every ending must remove the entity exactly once and must not
/// let the skip key leak into the following dialogue.
/// </summary>
public sealed class MovieSessionTests
{
    [Fact]
    public void SkippableMovieEndsOnSkip()
    {
        var media = new FakeMovie(playing: true);
        var session = new MovieSession(EntityQuery.Parse("MoviePlay"), media, skippable: true, Deadline());

        Assert.Equal(MovieEndReason.Running, session.Evaluate(TimeSpan.Zero, skipRequested: false));
        Assert.False(session.IsFinished);

        Assert.Equal(MovieEndReason.Skipped, session.Evaluate(TimeSpan.Zero, skipRequested: true));
        Assert.True(session.IsFinished);

        // A second evaluation must not report another ending.
        Assert.Equal(MovieEndReason.AlreadyFinished, session.Evaluate(TimeSpan.Zero, skipRequested: true));
    }

    [Fact]
    public void NonSkippableMovieIgnoresSkipButEndsWhenPlayedOut()
    {
        var media = new FakeMovie(playing: true);
        var session = new MovieSession(EntityQuery.Parse("MoviePlay"), media, skippable: false, Deadline());

        Assert.Equal(MovieEndReason.Running, session.Evaluate(TimeSpan.Zero, skipRequested: true));
        Assert.False(session.IsFinished);

        media.Playing = false;
        Assert.Equal(MovieEndReason.PlayedOut, session.Evaluate(TimeSpan.Zero, skipRequested: false));
        Assert.True(session.IsFinished);
    }

    [Fact]
    public void MovieEndsWhenPlaybackFinishesNaturally()
    {
        var media = new FakeMovie(playing: true);
        var session = new MovieSession(EntityQuery.Parse("MoviePlay"), media, skippable: true, Deadline());

        Assert.Equal(MovieEndReason.Running, session.Evaluate(TimeSpan.Zero, skipRequested: false));
        media.Playing = false;
        Assert.Equal(MovieEndReason.PlayedOut, session.Evaluate(TimeSpan.Zero, skipRequested: false));
    }

    [Fact]
    public void MovieEndsWhenTheDeadlinePasses()
    {
        var media = new FakeMovie(playing: true);
        TimeSpan deadline = TimeSpan.FromSeconds(10);
        var session = new MovieSession(EntityQuery.Parse("MoviePlay"), media, skippable: false, deadline);

        Assert.Equal(MovieEndReason.Running, session.Evaluate(TimeSpan.FromSeconds(9), skipRequested: false));
        Assert.Equal(MovieEndReason.TimedOut, session.Evaluate(deadline, skipRequested: false));
        Assert.True(session.IsFinished);
    }

    [Fact]
    public async Task SkippingReleasesTheWaitSoTheThreadContinues()
    {
        World world = CreateWorld(out Thread thread);
        var pipe = new Pipe();
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        source.Play(pipe.Reader);
        var media = new FakeMediaEntity("MoviePlay", thread, source);
        world.AddEntity(media);
        world.BeginFrame();

        EntityQuery query = EntityQuery.Parse("MoviePlay");
        var session = new MovieSession(query, media, skippable: true, Deadline());
        thread.Wait(Thread.WaitOperation.MediaCompleted(query, TimeSpan.FromSeconds(30)));

        // While playing, the media wait condition is not satisfied.
        Assert.False(Thread.IsMediaIdle(world, query));

        Assert.Equal(MovieEndReason.Skipped, session.Evaluate(TimeSpan.Zero, skipRequested: true));
        source.Stop();

        // Once the movie is gone the wait condition holds, so the VM can resume.
        Assert.True(Thread.IsMediaIdle(world, query));
        await Task.CompletedTask;
    }

    [Fact]
    public void MovieThatNeverStartsEndsImmediately()
    {
        var media = new FakeMovie(playing: false);
        var session = new MovieSession(EntityQuery.Parse("MoviePlay"), media, skippable: false, Deadline());
        Assert.Equal(MovieEndReason.PlayedOut, session.Evaluate(TimeSpan.Zero, skipRequested: false));
    }

    private static TimeSpan Deadline() => TimeSpan.FromSeconds(30);

    private sealed class FakeMovie(bool playing) : IMediaEntity
    {
        public bool Playing { get; set; } = playing;
        public bool IsMediaPlaying => Playing;
        public bool IsLooping => false;
        public bool IsMediaFinished => !IsMediaPlaying;
        public bool DestroyWhenIdle => false;
        public void Stop() => Playing = false;
        public void SuspendMedia() { }
        public void ResumeMedia() { }
    }

    private sealed class FakeMediaEntity : Entity, IMediaEntity
    {
        private readonly AudioSource _source;

        public FakeMediaEntity(EntityName name, Entity? parent, AudioSource source) : base(name, parent)
        {
            _source = source;
        }

        public bool IsMediaPlaying => _source.IsPlaying;
        public bool IsLooping => false;
        public bool IsMediaFinished => !IsMediaPlaying;
        public void Stop() => _source.Stop();
        public void SuspendMedia() => _source.Pause();
        public void ResumeMedia() => _source.Resume();
    }

    private static World CreateWorld(out Thread thread)
    {
        var process = new Process(EntityName.Parse("test"), null, new NitroSharp.Text.FontSettings());
        thread = new Thread(EntityName.Parse("main"), process, default, isMain: true);
        return new World(process, thread);
    }
}
