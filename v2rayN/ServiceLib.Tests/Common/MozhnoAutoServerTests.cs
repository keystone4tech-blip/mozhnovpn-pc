namespace ServiceLib.Tests.Common;

public class MozhnoAutoServerTests
{
    [Test]
    public async Task PickBest_ShouldChooseMinimalPositiveDelay()
    {
        var best = MozhnoAutoServer.PickBest([
            ("fi", 120),
            ("de", 45),
            ("se", 93),
            ("ru", 30),
        ]);

        await best.Should().BeEqualTo("ru");
    }

    [Test]
    public async Task PickBest_ShouldIgnoreZeroAndNegativeDelays()
    {
        var best = MozhnoAutoServer.PickBest([
            ("fi", 0),
            ("de", -1),
            ("se", 93),
        ]);

        await best.Should().BeEqualTo("se");
    }

    [Test]
    public async Task PickBest_ShouldReturnNullWhenNothingMeasured()
    {
        var best = MozhnoAutoServer.PickBest([("fi", 0), ("de", 0)]);
        await best.Should().BeNull();

        var empty = MozhnoAutoServer.PickBest(Array.Empty<(string, int)>());
        await empty.Should().BeNull();
    }

    [Test]
    public async Task PickBest_ShouldKeepFirstOnEqualDelay()
    {
        var best = MozhnoAutoServer.PickBest([
            ("de", 42),
            ("se", 42),
        ]);

        await best.Should().BeEqualTo("de");
    }

    [Test]
    public async Task PickBestModel_ShouldWorkOnProfileList()
    {
        var items = new List<ProfileItemModel>
        {
            new() { IndexId = "a", Remarks = "FI Finland", Delay = 0 },
            new() { IndexId = "b", Remarks = "DE Germany", Delay = 88 },
            new() { IndexId = "c", Remarks = "SE Sweden", Delay = 17 },
        };

        var best = MozhnoAutoServer.PickBestModel(items);

        await best.Should().BeEqualTo("c");
        await MozhnoAutoServer.AllMeasured(items).Should().BeFalse();
    }

    [Test]
    public async Task AllMeasured_ShouldBeTrueWhenEveryServerHasDelay()
    {
        var items = new List<ProfileItemModel>
        {
            new() { IndexId = "a", Delay = 12 },
            new() { IndexId = "b", Delay = 34 },
        };

        await MozhnoAutoServer.AllMeasured(items).Should().BeTrue();
        await MozhnoAutoServer.AllMeasured(new List<ProfileItemModel>()).Should().BeFalse();
    }

    [Test]
    public async Task RowTitle_ShouldMatchTvLabel()
    {
        await MozhnoAutoServer.RowTitle.Should().BeEqualTo("⚡ Авто (все сервера)");
    }
}
