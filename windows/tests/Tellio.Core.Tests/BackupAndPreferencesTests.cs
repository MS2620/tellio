using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tellio.Core.Backup;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Xunit;

namespace Tellio.Core.Tests;

public class BackupAndPreferencesTests
{
    [Fact]
    public void Backup_SealAndOpen_RoundTripsWithAppleReferenceDates()
    {
        long m3uChannelId = 4_123_456_789_012L; // > Int32.MaxValue like M3U.stableID
        var prefs = new Preferences
        {
            CatalogueLanguage = "pt-PT",
            TmdbRegion = "PT",
            FavouriteChannelIDs = [m3uChannelId],
            ChannelNames = new Dictionary<long, string> { [m3uChannelId] = "RTP 1" }
        };

        var payload = new BackupPayload
        {
            Version = 1,
            Created = new DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.Zero),
            TmdbToken = "tmdb_test_token",
            Xtream = new XtreamAccount { Id = "acc1", Server = "http://tv.example.com", Username = "u", Password = "p" },
            Addons = [new AddonEntry { ManifestURL = "https://addon.example/manifest.json", Name = "TestAddon", ChosenUses = [AddonUse.Movies] }],
            Preferences = prefs.Encode(),
            WatchHistory = new WatchHistory.Snapshot
            {
                Entries =
                [
                    new WatchEntry
                    {
                        Context = new WatchContext
                        {
                            Item = new TMDBItem { Id = 603, Title = "The Matrix", MediaType = "movie" },
                            ImdbID = "tt0133093"
                        },
                        Position = 1234.5,
                        Duration = 8160,
                        Updated = new DateTimeOffset(2026, 12, 1, 19, 30, 0, TimeSpan.Zero),
                        Watched = false
                    }
                ],
                WatchedSeries = ["tv-1399"],
                DismissedNextUp = []
            },
            ParentalPIN = "1234",
            XtreamAccounts = [new XtreamAccount { Id = "acc1", Server = "http://tv.example.com", Username = "u", Password = "p" }]
        };

        byte[] sealedBox = BackupService.Seal(payload, "ABCD2345", "secret-pass");
        Assert.Null(BackupService.Open(sealedBox, "WRONG123", "secret-pass"));
        Assert.Null(BackupService.Open(sealedBox, "ABCD2345", "wrong-pass"));

        var opened = BackupService.Open(sealedBox, "ABCD2345", "secret-pass");
        Assert.NotNull(opened);
        Assert.Equal("tmdb_test_token", opened!.TmdbToken);
        Assert.Equal("1234", opened.ParentalPIN);
        Assert.Single(opened.Addons);
        Assert.Contains(AddonUse.Movies, opened.Addons[0].Uses);

        var decodedPrefs = Preferences.Decode(opened.Preferences);
        Assert.NotNull(decodedPrefs);
        Assert.Equal("pt-PT", decodedPrefs!.CatalogueLanguage);
        Assert.Contains(m3uChannelId, decodedPrefs.FavouriteChannelIDs);
        Assert.Equal("RTP 1", decodedPrefs.ChannelNames[m3uChannelId]);
    }

    [Fact]
    public void Backup_DecodesSwiftCryptoKitPayloadWithAppleEpochDates()
    {
        // Simulate a raw Swift JSONEncoder backup sealed with CryptoKit HKDF("Tellio backup v1", "tellio")
        double swiftCreated = (new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero) - AppleReferenceDateConverter.AppleEpoch).TotalSeconds;
        var legacyPrefsJson = """{"tmdbLanguage":"pt-PT","favouriteChannelIDs":[5000000000001],"channelNames":[5000000000001,"Custom Name"]}""";
        var prefsB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(legacyPrefsJson));
        var swiftJson = $$"""
        {
          "version": 1,
          "created": {{swiftCreated.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
          "tmdbToken": "tok",
          "xtream": {"id":"x1","server":"http://a.test","username":"u","password":"p","name":"Main","playlistURL":"","guideURL":""},
          "addons": [],
          "preferences": "{{prefsB64}}",
          "watchHistory": {"entries":[],"watchedSeries":[],"dismissedNextUp":[]},
          "reminders": []
        }
        """;

        byte[] key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes("XYZ23456:pw"), 32,
            Encoding.UTF8.GetBytes("Tellio backup v1"), Encoding.UTF8.GetBytes("tellio"));
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] plain = Encoding.UTF8.GetBytes(swiftJson);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[16];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag);
        byte[] combined = [.. nonce, .. cipher, .. tag];

        var opened = BackupService.Open(combined, "XYZ23456", "pw");
        Assert.NotNull(opened);
        Assert.Equal(2026, opened!.Created.UtcDateTime.Year);
        Assert.Equal(11, opened.Created.UtcDateTime.Month);

        var decodedPrefs = Preferences.Decode(opened.Preferences);
        Assert.NotNull(decodedPrefs);
        Assert.Equal("pt-PT", decodedPrefs!.CatalogueLanguage);
        Assert.Contains(5000000000001L, decodedPrefs.FavouriteChannelIDs);
        Assert.Equal("Custom Name", decodedPrefs.ChannelNames[5000000000001L]);
    }

    [Fact]
    public void QualitySort_TidiesAndTagsHevcDuplicates()
    {
        var cats = new List<XtreamCategory>
        {
            new("1", "UK | Sports"),
            new("2", "UK | Sports HEVC")
        };
        var channels = new List<XtreamChannel>
        {
            new() { Id = 10, Name = "UK | Sky Sports Main Event FHD", CategoryID = "1" },
            new() { Id = 11, Name = "UK | Sky Sports Main Event FHD HEVC", CategoryID = "2" }
        };

        var tidied = QualitySort.Apply(channels, new HashSet<string> { "1", "2" }, new Dictionary<long, string>(), cats);
        Assert.Equal("Sky Sports Main Event", tidied[0].Name);
        Assert.Equal("Sky Sports Main Event · HEVC", tidied[1].Name);
        Assert.Equal("UK | Sports FHD", tidied[0].FolderName);
        Assert.Equal("1", tidied[0].FolderGroupID);
        Assert.Equal("1", tidied[1].FolderGroupID);
    }

    [Fact]
    public void M3U_ParsesAndFiltersVod()
    {
        var m3u = """
        #EXTM3U url-tvg="https://epg.example/guide.xml.gz"
        #EXTINF:-1 tvg-id="bbc1.uk" tvg-logo="https://img/bbc1.png" group-title="UK",BBC One HD
        https://stream.example/live/bbc1.ts
        #EXTINF:-1 group-title="Movies",Sample Movie
        https://stream.example/movie/sample.mkv
        """;

        var playlist = M3UPlaylist.Parse(m3u);
        Assert.Equal("https://epg.example/guide.xml.gz", playlist.GuideUrl?.AbsoluteUri);
        Assert.Single(playlist.Entries);
        Assert.Equal("BBC One HD", playlist.Entries[0].Name);
        Assert.Equal("bbc1.uk", playlist.Entries[0].GuideID);
        Assert.True(playlist.Entries[0].Id > 0);
    }

    [Fact]
    public void StremioStream_DetectsCompatibilityUnicodeResolution()
    {
        var stream = new StremioStream("Torrentio\n4K", "Example 𝗙𝗛𝗗", null, "https://cdn.example/video.mkv", null, null);
        Assert.Equal(2160, stream.Resolution);

        var fhdOnly = new StremioStream("Addon", "Movie 𝗙𝗛𝗗", null, "https://cdn.example/video.mkv", null, null);
        Assert.Equal(1080, fhdOnly.Resolution);
    }

    [Fact]
    public void BuiltInSecrets_UnscramblesXorToken()
    {
        var mask = Encoding.UTF8.GetBytes("T3ll10-sh3lf-m4sk-2026");
        var plain = Encoding.UTF8.GetBytes("my-secret-tmdb-token");
        var xored = plain.Select((b, i) => (byte)(b ^ mask[i % mask.Length])).ToArray();
        var token = "x1:" + Convert.ToBase64String(xored);

        Assert.Equal("my-secret-tmdb-token", BuildMetadata.UnscrambleToken(token));
    }
}
