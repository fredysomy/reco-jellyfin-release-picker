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
}
