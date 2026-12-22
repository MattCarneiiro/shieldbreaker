using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

public class CommandDispatcherTests
{
    [Fact]
    public void DispatchesOnlyTheRequestedDomain()
    {
        var music = new StopCommands("music");
        var player = new StopCommands("player");
        var dispatcher = new CommandDispatcher(music, player);

        Assert.Contains("music.stop", dispatcher.Help);
        Assert.Contains("player.stop", dispatcher.Help);
        Assert.Equal("music", dispatcher.Dispatch(" MUSIC.Stop ").Message);
        Assert.Equal(1, music.Calls);
        Assert.Equal(0, player.Calls);
        Assert.Equal("player", dispatcher.Dispatch("player.stop").Message);
        Assert.Equal(1, player.Calls);
    }

    [Fact]
    public void RejectsDuplicateRoutesAtStartupIgnoringCase()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new CommandDispatcher(new StopCommands("music"), new StopCommands("MUSIC")));

        Assert.Contains("MUSIC.stop", error.Message);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("music.stop extra")]
    [InlineData("music.stop; host.exit")]
    public void UnknownInputExecutesNothingAndIsNotEchoed(string input)
    {
        var music = new StopCommands("music");
        var dispatcher = new CommandDispatcher(music);

        var result = dispatcher.Dispatch(input);

        Assert.Equal(new CommandResult("Unknown command. Commands: music.stop"), result);
        Assert.Equal(0, music.Calls);
    }

    [Fact]
    public void BlankLineDoesNothing()
    {
        var dispatcher = new CommandDispatcher(new StopCommands("music"));
        Assert.Equal(new CommandResult(), dispatcher.Dispatch(" \t "));
    }

    private sealed class StopCommands(string domain) : ICommandHandler
    {
        public string Domain => domain;
        public int Calls { get; private set; }

        public IReadOnlyDictionary<string, Func<CommandResult>> Actions =>
            new Dictionary<string, Func<CommandResult>> { ["stop"] = Stop };

        private CommandResult Stop()
        {
            Calls++;
            return new CommandResult(Domain);
        }
    }
}
