using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RecoPlus.ReleasePicker;
using Xunit;

namespace RecoPlus.Tests;

public class ReleaseClientTests
{
    private sealed class Fake : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Seen = new();
        public readonly List<string> Bodies = new();
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _f;

        public Fake(Func<HttpRequestMessage, HttpResponseMessage> f) => _f = f;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add(request);
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return _f(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, object body)
        => new(code) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    [Fact]
    public async Task RadarrListsMoviesAndSearchesAndGrabsReleases()
    {
        var fake = new Fake(r =>
        {
            var path = r.RequestUri!.PathAndQuery;
            if (path == "/api/v3/movie")
            {
                return Json(HttpStatusCode.OK, new object[]
                {
                    new { id = 1, title = "Have", year = 2020, hasFile = true, added = "2020-01-01T00:00:00Z", movieFile = new { relativePath = "Have.mkv", size = 1000L } },
                    new { id = 2, title = "Missing", year = 2021, hasFile = false, added = "2021-01-01T00:00:00Z" },
                });
            }

            if (path == "/api/v3/release?movieId=2")
            {
                return Json(HttpStatusCode.OK, new object[]
                {
                    new
                    {
                        guid = "rel-1", indexerId = 7, indexer = "Indexer", title = "Movie 1080p", size = 2000L, seeders = 9, leechers = 2,
                        quality = new { quality = new { name = "Bluray-1080p" } }, languages = new[] { new { name = "English" } }, age = 3.5,
                        protocol = "torrent", rejections = new[] { "Unknown Movie" },
                    },
                });
            }

            return Json(HttpStatusCode.OK, new { version = "5.1.0" });
        });
        var cl = new RadarrClient(new HttpClient(fake), "http://radarr:7878/", "radarr-secret-1234");
        var movies = await cl.MoviesAsync(CancellationToken.None);
        Assert.Equal(new[] { "Missing", "Have" }, movies.Select(m => m.Title));
        Assert.Equal("Have.mkv", movies[1].File);
        Assert.Equal(1000L, movies[1].Size);
        var releases = await cl.ReleasesAsync(2, CancellationToken.None);
        var r = releases.Single();
        Assert.Equal("rel-1", r.Guid);
        Assert.Equal(7, r.IndexerId);
        Assert.Equal("Bluray-1080p", r.Quality);
        Assert.Equal("English", r.Languages.Single());
        Assert.Equal(3.5, r.AgeDays);
        Assert.Equal("Unknown Movie", r.Rejections.Single());
        await cl.GrabAsync("rel-1", 7, CancellationToken.None);
        Assert.Contains("\"guid\":\"rel-1\"", fake.Bodies[^1], StringComparison.Ordinal);
        Assert.Contains("\"indexerId\":7", fake.Bodies[^1], StringComparison.Ordinal);
        Assert.Equal("radarr-secret-1234", fake.Seen[0].Headers.GetValues("X-Api-Key").Single());
        Assert.Equal("5.1.0", await cl.VersionAsync(CancellationToken.None));
    }

    [Fact]
    public async Task SonarrListsSeriesEpisodesAndSearchesWithSeasonAndOptionalEpisode()
    {
        var paths = new List<string>();
        var fake = new Fake(r =>
        {
            paths.Add(r.RequestUri!.PathAndQuery);
            if (r.RequestUri!.AbsolutePath == "/api/v3/series")
            {
                return Json(HttpStatusCode.OK, new object[]
                {
                    new { id = 3, title = "Show", year = 2019, added = "2022-01-01T00:00:00Z", statistics = new { episodeCount = 10, episodeFileCount = 0 },
                        seasons = new object[] { new { seasonNumber = 2, monitored = true, statistics = new { episodeCount = 5, episodeFileCount = 0 } }, new { seasonNumber = 1, monitored = true, statistics = new { episodeCount = 5, episodeFileCount = 0 } } } },
                });
            }

            if (r.RequestUri!.AbsolutePath == "/api/v3/episode")
            {
                return Json(HttpStatusCode.OK, new object[]
                {
                    new { id = 40, seasonNumber = 1, episodeNumber = 2, title = "Two", airDateUtc = "2019-01-02T00:00:00Z", hasFile = false, monitored = true },
                    new { id = 39, seasonNumber = 1, episodeNumber = 1, title = "One", hasFile = true, monitored = true },
                });
            }

            return Json(HttpStatusCode.OK, new object[]
            {
                new { guid = "son-1", indexerId = 4, indexer = "Idx", title = "Show S01E01 1080p", size = 500L, seeders = 3, protocol = "usenet",
                    quality = new { quality = new { name = "WEBDL-1080p" } }, languages = new[] { new { name = "French" } }, seasonNumber = 1, mappedSeasonNumber = 1, rejections = Array.Empty<string>() },
            });
        });
        var cl = new SonarrClient(new HttpClient(fake), "http://sonarr:8989", "sonarr-secret-1234");
        var series = await cl.SeriesAsync(CancellationToken.None);
        Assert.Equal("Show", series.Single().Title);
        Assert.Equal(new[] { 1, 2 }, series.Single().Seasons.Select(s => s.SeasonNumber));
        Assert.False(series.Single().HasFile);
        var episodes = await cl.EpisodesAsync(3, 1, CancellationToken.None);
        Assert.Equal(new[] { 39, 40 }, episodes.Select(e => e.Id));
        var releases = await cl.ReleasesAsync(3, 1, null, CancellationToken.None);
        Assert.Equal(1, releases.Single().SeasonNumber);
        Assert.Equal("WEBDL-1080p", releases.Single().Quality);
        await cl.ReleasesAsync(3, 0, 2, CancellationToken.None);
        Assert.Equal("/api/v3/episode?seriesId=3&seasonNumber=1", paths[1]);
        Assert.Equal("/api/v3/release?seriesId=3&seasonNumber=1", paths[2]);
        Assert.Equal("/api/v3/release?seriesId=3&seasonNumber=0&episodeNumber=2", paths[3]);
        await cl.GrabAsync("son-1", 4, CancellationToken.None);
        Assert.Contains("\"indexerId\":4", fake.Bodies[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ErrorsAreReadableAndNeverLeakTheKeyOrFollowRedirects()
    {
        var fake = new Fake(r => r.RequestUri!.AbsolutePath switch
        {
            "/api/v3/movie" => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("http://elsewhere:7878/movie?key=x") } },
            "/api/v3/series" => Json(HttpStatusCode.Unauthorized, new { }),
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>bad</html>") },
        });
        var radarr = new RadarrClient(new HttpClient(fake), "http://radarr:7878", "secret-key-9999");
        var moved = await Assert.ThrowsAsync<ArrException>(() => radarr.MoviesAsync(CancellationToken.None));
        Assert.Contains("http://elsewhere:7878/movie", moved.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-key-9999", moved.Message, StringComparison.Ordinal);
        var sonarr = new SonarrClient(new HttpClient(fake), "http://sonarr:8989", "secret-key-9999");
        var refused = await Assert.ThrowsAsync<ArrException>(() => sonarr.SeriesAsync(CancellationToken.None));
        Assert.Contains("401", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-key-9999", refused.Message, StringComparison.Ordinal);
        var badJson = await Assert.ThrowsAsync<ArrException>(() => sonarr.VersionAsync(CancellationToken.None));
        Assert.Contains("non-JSON", badJson.Message, StringComparison.Ordinal);
        Assert.Throws<ArrException>(() => new RadarrClient(new HttpClient(fake), "ftp://radarr", "k"));
        Assert.Throws<ArrException>(() => new RadarrClient(new HttpClient(fake), "http://radarr:7878", " "));
    }
}
