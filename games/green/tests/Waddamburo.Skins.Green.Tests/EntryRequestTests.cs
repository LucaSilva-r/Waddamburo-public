using System.Text.RegularExpressions;
using Waddamburo.Game.Don;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Tests;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Tests;

/// <summary>What Green's entry script asks of its host (EntrySceneHost.Take).</summary>
public sealed partial class EntryRequestTests : IDisposable
{
    private readonly SyntheticDonPresentation _don = new();
    private readonly WdRequests _requests = new("entry");
    private readonly EntrySceneHost _host;

    public EntryRequestTests()
    {
        _host = new(new IndicatorParts(IndicatorPartsScene.Entry, countdown: true), new EntrySession()) { Don = _don };
        _host.Take(_requests);
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public void EveryRequestOfTheScriptIsTaken()
    {
        // The engine's own (EntryFlow, the app).
        string[] engine = ["player.join", "session.start", "entry.consumeBack", "drum.sounds", "seat.press", "sound.play"];
        var script = File.ReadAllText(Path.Combine(scripts(), "entry", "main.as"));
        Assert.DoesNotContain("Lumen.", script, StringComparison.Ordinal);
        var asked = Request().Matches(script).Select(static match => match.Groups[1].Value).Distinct().Except(engine).ToArray();
        Assert.Contains("costume.wear", asked);
        foreach (var name in asked)
            Assert.DoesNotContain("does not take", _requests.Take(name, []) ?? "", StringComparison.Ordinal);
    }

    // An unknown name reads as undefined: the script runs on, its feature silently off.
    [Fact]
    public void EveryNameGreensScriptsUseIsTheEngines()
    {
        var files = Directory.GetFiles(scripts(), "*.as", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        Assert.Empty(files.SelectMany(static file => Name().Matches(File.ReadAllText(file))
            .Select(static match => match.Groups[1].Value).Where(static name => WdNames.Find(name) is null)
            .Select(name => $"{Path.GetFileName(Path.GetDirectoryName(file))}: {name}")).Distinct());
    }

    private static string scripts()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "games", "green", "skin", "entry", "main.as")))
            directory = Path.GetDirectoryName(directory)!;
        return Path.Combine(directory, "games", "green", "skin");
    }

    [Fact]
    public void DonChanMovesAndDresses()
    {
        Assert.Null(ask("don.motion", "don_entry2P_out", null, 2));
        Assert.Equal(new DonMotionRequest(1, "don_entry2P_out", null), Assert.Single(_don.Requests));

        Assert.Null(ask("costume.wear", 1, 0, 10, 2, 3, 5));
        Assert.Null(ask("costume.wear", 2, 7, 0, 0, 0, 0));
        Assert.Equal([(0, new DonCostume(null, 10, 2, 3)), (1, DonCostume.FromWhole(7))], _don.Costumes);
        Assert.Equal([(0, 5), (1, 0)], _don.Accessories);
        Assert.NotNull(ask("costume.wear", 3, 0, 0, 0, 0, 0));
        Assert.NotNull(ask("costume.wear", 1, null, 0, 0, 0, 0));
    }

    [Fact]
    public void TheCountdownStandsUntilItRuns()
    {
        Assert.Null(ask("timer.set", 0.02));
        Thread.Sleep(40);
        Assert.Equal(1, _host.Session.TimeLeft); // seconds left, rounded up
        Assert.Null(ask("timer.run", true));
        Thread.Sleep(40);
        Assert.Equal(0, _host.Session.TimeLeft);
        Assert.Null(ask("timer.set", 15));
        Assert.Null(ask("timer.run", false));
        Assert.Equal(15, _host.Session.TimeLeft);
    }

    [Fact]
    public void OnlyAReadCardIsTaken()
    {
        Assert.NotNull(ask("card.take", 1));
        Assert.Null(ask("card.take", 0));
        _host.AttachEntry(new LumenPlayer(TestMovies.ResultDonMotionMovie(0, 0, 0), 1280, 720));
        Assert.True(_host.InsertCard(new(1, "Alice")));
        Assert.Null(ask("card.take", 0)); // no dialog is open yet: the card stays
        Assert.NotNull(_host.Card);
        Assert.Null(ask("card.take", 2));
        Assert.Null(_host.Card);
    }

    [Fact]
    public void AttachingDonToANewMovieResetsPreviousSceneState()
    {
        DonLumenBinding.Attach(new LumenPlayer(TestMovies.ResultDonMotionMovie(0, 0, 0), 1280, 720), _don);

        Assert.Equal(DonPresentationLayout.Standard, Assert.Single(_don.ResetLayouts));
    }

    private string? ask(string name, params object?[] arguments) => _requests.Take(name, [.. arguments.Select(static value => value switch
    {
        null => LumenHostValue.Undefined,
        string text => LumenHostValue.FromString(text),
        bool on => LumenHostValue.FromBoolean(on),
        _ => LumenHostValue.FromNumber(Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture)),
    })]);

    [GeneratedRegex("Wd\\.request\\(\"([^\"]+)\"")]
    private static partial Regex Request();

    // Whole names only: "costume." + part is put together as it runs.
    [GeneratedRegex("Wd\\.(?:get|has|on|request|count|item)\\(\"([^\"]+)\"\\s*[,)]")]
    private static partial Regex Name();
}
