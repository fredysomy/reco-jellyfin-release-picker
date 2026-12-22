using System;
using System.IO;
using Jellyfin.Plugin.RecoPlus.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace RecoPlus.Tests;

/// <summary>Secrets: what is in use is what is on disk, even when a write fails.</summary>
public class SecretStoreTests
{
    [Fact]
    public void AFailedWriteChangesNothingAndTheBindingOfAnOldSecretNeverFailsTheReader()
    {
        var dir = Directory.CreateTempSubdirectory("recoplus-secrets-").FullName;
        try
        {
            var path = Path.Join(dir, "data", "secrets.json");
            var store = new SecretStore(NullLogger<SecretStore>.Instance, () => path);
            store.Set(SecretStore.SeerrApiKey, "old-key-1234", "http://seerr:5055");
            Assert.Equal("old-key-1234", store.GetFor(SecretStore.SeerrApiKey, "http://seerr:5055"));

            // the data folder can no longer be written (a file stands where the folder was): the write fails, and the key
            // in use stays the one on disk (before, memory already held the new key and lost it at the next restart)
            Directory.Delete(Path.Join(dir, "data"), true);
            File.WriteAllText(Path.Join(dir, "data"), "blocker");
            Assert.ThrowsAny<IOException>(() => store.Set(SecretStore.SeerrApiKey, "new-key-9999", "http://seerr:5055"));
            Assert.Equal("old-key-1234", store.GetFor(SecretStore.SeerrApiKey, "http://seerr:5055"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
    [Fact]
    public void RadarrAndSonarrKeysUseTheSameBoundSecretStore()
    {
        var dir = Directory.CreateTempSubdirectory("recoplus-secrets-").FullName;
        try
        {
            var store = new SecretStore(NullLogger<SecretStore>.Instance, () => Path.Join(dir, "secrets.json"));
            Assert.True(SecretStore.IsKnown(SecretStore.RadarrApiKey));
            Assert.True(SecretStore.IsKnown(SecretStore.SonarrApiKey));
            Assert.False(SecretStore.IsKnown("OtherKey"));
            Assert.Throws<ArgumentException>(() => store.Set("OtherKey", "x"));

            store.Set(SecretStore.RadarrApiKey, "radarr-key-1234", "http://radarr:7878");
            Assert.Equal("radarr-key-1234", store.GetFor(SecretStore.RadarrApiKey, "http://RADARR:7878/"));
            Assert.Null(store.GetFor(SecretStore.RadarrApiKey, "http://other:7878"));
            Assert.True(store.BoundElsewhere(SecretStore.RadarrApiKey, "http://other:7878"));

            // values typed in the form are trimmed; without one, the binding lookup delegates to the service URL
            Assert.Equal("http://radarr:7878", store.BoundUrlFor(SecretStore.RadarrApiKey, "  http://radarr:7878  "));
            Assert.Null(store.BoundUrlFor("OtherKey", " "));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

}
