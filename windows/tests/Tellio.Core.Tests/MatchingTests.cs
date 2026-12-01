using Tellio.Core.Services;
using Xunit;

namespace Tellio.Core.Tests;

public class MatchingTests
{
    private static ListingMatcher.Team Team(string name, string[]? aliases = null, string? code = null)
    {
        var full = GuideText.Phrase(name);
        var others = TeamNames.Aliases(name, aliases).Where(a => a != full).OrderByDescending(a => a.Length);
        var names = new[] { full }.Concat(others).Where(n => n.Length >= 3);
        return new ListingMatcher.Team(names, code);
    }

    public static IEnumerable<object[]> MatchCases()
    {
        var wolves = Team("Wolverhampton Wanderers", ["Wolves"], "WOL");
        var manU = Team("Manchester United", ["Man United"], "MUN");
        var liverpool = Team("Liverpool", code: "LIV");
        var brighton = Team("Brighton & Hove Albion", ["Brighton"], "BHA");
        var arsenal = Team("Arsenal", code: "ARS");
        var bayern = Team("Bayern Munich", ["Bayern"], "BAY");
        var psg = Team("Paris Saint-Germain", ["PSG"], "PSG");
        var stEtienne = Team("Saint-Étienne", code: "STE");
        var lyon = Team("Olympique Lyonnais", ["Lyon"], "LYON");

        yield return ["MUN v LIV", manU, liverpool, true];
        yield return ["MUN-LIV", manU, liverpool, false];
        yield return ["MUN - LIV", manU, liverpool, true];
        yield return ["LIV @ MUN", manU, liverpool, true];
        yield return ["Wolverhampton Wanderes v Man Utd", wolves, manU, true];
        yield return ["Wolves vs Manchester Utd", wolves, manU, true];
        yield return ["Premier League: Brighton & Hove v Arsenal | 20:00", brighton, arsenal, true];
        yield return ["EPL - Brighton - Arsenal", brighton, arsenal, true];
        yield return ["Arsenal W v Brighton W", arsenal, brighton, false];
        yield return ["Bayern Munchen v PSG", bayern, psg, true];
        yield return ["Bayern München II v Paris SG", bayern, psg, false];
        yield return ["Saint-Etienne vs Lyon (Ligue 1) [HD]", stEtienne, lyon, true];
        yield return ["St Etienne v Lyon", stEtienne, lyon, true];
        yield return ["Brighton and Hove Albion v Arsenal", brighton, arsenal, true];
        yield return ["Bayern v Man Utd", bayern, manU, true];
        yield return ["Man Utd v Bayern Munich 2 Jan 2027 · 20:00", bayern, manU, true];
        yield return ["Manchester v Liverpool", manU, liverpool, false];
        yield return ["Man City v Liverpool", manU, liverpool, false];
        yield return ["Liverpool v Everton", manU, liverpool, false];
        yield return ["Arsenal v Liverpool", manU, liverpool, false];
        yield return ["LIVE: Man Utd x Liverpool 25/11 20:00", manU, liverpool, true];
        yield return ["United v Liverpool", manU, liverpool, false];
        yield return ["Wolves U21 v Man Utd U21", wolves, manU, false];
        yield return ["Example Sports Main Event", manU, liverpool, false];
        yield return ["US| EXAMPLE TV PPV 055 [Wolves vs. Man Utd]", wolves, manU, true];
        yield return ["UK: Example Sports 2 (Liverpool v Manchester United)", manU, liverpool, true];
        yield return ["EXAMPLE TV 12 [Arsenal v Brighton W]", arsenal, brighton, false];
        yield return ["EXAMPLE TV 12 [Liverpool v Everton]", manU, liverpool, false];
        yield return ["EXAMPLE TV 12 [HD] Bayern v PSG", bayern, psg, false];
        yield return ["EXAMPLE TV 12 [HD]", bayern, psg, false];
    }

    [Theory]
    [MemberData(nameof(MatchCases))]
    public void ListingMatcher_MatchesExpectedTitles(string title, ListingMatcher.Team home, ListingMatcher.Team away, bool expected)
    {
        Assert.Equal(expected, ListingMatcher.IsMatch(title, home, away));
    }

    [Theory]
    [InlineData("Arsenal v Spurs · 25 Nov 2026 · 08:00", "2026-11-25 08:00", true)]
    [InlineData("2026-11-25T20:00Z Arsenal v Spurs", "2026-11-25 20:00", true)]
    [InlineData("2026-11-25 20:00 Arsenal v Spurs", "2026-11-25 20:00", false)]
    [InlineData("Arsenal v Spurs 25/11/2026 19:45", "2026-11-25 19:45", false)]
    [InlineData("Arsenal v Spurs 25.11. 20:00 UTC", "2026-11-25 20:00", true)]
    [InlineData("Arsenal v Spurs Nov 25", "2026-11-25 12:00", false)]
    [InlineData("Wed 25 Nov - Arsenal v Spurs", "2026-11-25 12:00", false)]
    [InlineData("Arsenal v Spurs 11/25", "2026-11-25 12:00", false)]
    [InlineData("Arsenal v Spurs 2 Jan", "2027-01-02 12:00", false)]
    [InlineData("Arsenal v Spurs tomorrow", "2026-11-25 12:00", false)]
    [InlineData("Arsenal v Spurs", null, false)]
    public void ListingDates_FindsExpectedDate(string text, string? expectedUtc, bool precise)
    {
        var refDate = new DateTimeOffset(2026, 11, 25, 20, 0, 0, TimeSpan.Zero);
        var nowDate = new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);

        var found = ListingDates.Find(text, refDate, nowDate);
        if (expectedUtc is null)
        {
            Assert.Null(found);
        }
        else
        {
            Assert.NotNull(found);
            Assert.Equal(expectedUtc, found!.Date.UtcDateTime.ToString("yyyy-MM-dd HH:mm"));
            Assert.Equal(precise, found.Precise);
        }
    }

    [Theory]
    [InlineData("US| EXAMPLE TV PPV 055 [Wolves vs. Man Utd]", "Wolves vs. Man Utd", "EXAMPLE TV PPV 055")]
    [InlineData("(FHD) : EXAMPLE SPORTS PREMIER", "EXAMPLE SPORTS PREMIER", null)]
    [InlineData("UK: Example Sports 2 (Liverpool v Everton)", "Liverpool v Everton", "Example Sports 2")]
    [InlineData("Arsenal v Spurs", "Arsenal v Spurs", null)]
    [InlineData("[HD] Example Sports 1", "Example Sports 1", null)]
    public void ListingTitle_PartsMatchExpected(string listing, string expectedTitle, string? expectedChannel)
    {
        var (title, channel) = ListingTitle.Parts(listing);
        Assert.Equal(expectedTitle, title);
        Assert.Equal(expectedChannel, channel);
    }
}
